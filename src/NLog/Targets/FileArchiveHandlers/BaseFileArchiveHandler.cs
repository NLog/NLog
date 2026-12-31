//
// Copyright (c) 2004-2024 Jaroslaw Kowalski <jaak@jkowalski.net>, Kim Christensen, Julian Verdurmen
//
// All rights reserved.
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions
// are met:
//
// * Redistributions of source code must retain the above copyright notice,
//   this list of conditions and the following disclaimer.
//
// * Redistributions in binary form must reproduce the above copyright notice,
//   this list of conditions and the following disclaimer in the documentation
//   and/or other materials provided with the distribution.
//
// * Neither the name of Jaroslaw Kowalski nor the names of its
//   contributors may be used to endorse or promote products derived from this
//   software without specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
// AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
// IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
// ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
// LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
// CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
// SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
// INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
// CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
// ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF
// THE POSSIBILITY OF SUCH DAMAGE.
//

namespace NLog.Targets.FileArchiveHandlers
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using NLog.Common;
    using NLog.Internal;

    internal class BaseFileArchiveHandler
    {
        protected readonly FileTarget _fileTarget;

        public BaseFileArchiveHandler(FileTarget fileTarget)
        {
            _fileTarget = fileTarget;
        }

        protected bool DeleteOldFilesBeforeArchive(string filePath, bool initialFileOpen, bool parseArchiveSequenceNo, string? excludeFileName = null, bool suffixedFileNames = false)
        {
            // Get all files matching the filename, order by timestamp, and when same timestamp then order by filename
            //  - First start with removing the oldest files
            string fileDirectory = Path.GetDirectoryName(filePath) ?? string.Empty;
            // Replace all non-letter with '*' replace all '**' with single '*'
            string fileWildcard = GetDeleteOldFileNameWildcard(filePath);
            // Without digits in the filename the wildcard is 'filename*.ext', which also matches files like 'filename2.ext'
            var rollingFileName = (parseArchiveSequenceNo || (suffixedFileNames && !HasDigits(filePath))) ? Path.GetFileName(filePath) : null;
            return DeleteOldFilesBeforeArchive(fileDirectory, fileWildcard, initialFileOpen, parseArchiveSequenceNo, excludeFileName, rollingFileName);
        }

        protected bool DeleteOldFilesBeforeArchive(string fileDirectory, string fileWildcard, bool initialFileOpen, bool parseArchiveSequenceNo, string? excludeFileName = null, string? rollingFileName = null)
        {
            try
            {
                if (string.IsNullOrEmpty(fileWildcard))
                    return false;

                if (string.IsNullOrEmpty(fileDirectory))
                    return false;

                var directoryInfo = new DirectoryInfo(fileDirectory);
                if (!directoryInfo.Exists)
                {
                    InternalLogger.Debug("{0}: Archive cleanup found no files matching wildcard '{1}' in directory: {2}", _fileTarget, fileWildcard, fileDirectory);
                    return false;
                }

                var fileInfos = directoryInfo.GetFiles(fileWildcard);
                if (rollingFileName != null)
                    fileInfos = FilterRollingFiles(fileInfos, rollingFileName);
                InternalLogger.Debug("{0}: Archive cleanup found {1} files matching wildcard '{2}' in directory: {3}", _fileTarget, fileInfos.Length, fileWildcard, fileDirectory);
                if (fileInfos.Length == 0)
                    return false;

                int maxArchiveFiles = ResolveMaxArchiveFiles(initialFileOpen);
                if (maxArchiveFiles >= fileInfos.Length && _fileTarget.MaxArchiveDays <= 0)
                    return false;

                var archiveCleanupReason = (_fileTarget.MaxArchiveFiles < 0 && _fileTarget.MaxArchiveDays > 0) ? $"MaxArchiveDays={_fileTarget.MaxArchiveDays}" : $"MaxArchiveFiles={_fileTarget.MaxArchiveFiles}";
                if (initialFileOpen && _fileTarget.DeleteOldFileOnStartup)
                    archiveCleanupReason = "DeleteOldFileOnStartup=true";

                int fileWildcardStartIndex = fileWildcard.IndexOf('*');
                int fileWildcardEndIndex = (fileWildcardStartIndex >= 0 && fileWildcardStartIndex == fileWildcard.LastIndexOf('*')) ? fileWildcard.Length - fileWildcardStartIndex : -1;
                if (!parseArchiveSequenceNo && _fileTarget._archiveSuffixFormatHasLetters)
                    fileWildcardEndIndex = -1;  // Archive-files can have letters, so letters cannot be used to recognize files from other targets

                bool oldFilesDeleted = false;
                foreach (var cleanupFileInfo in FileInfoDateTime.CleanupFiles(fileInfos, maxArchiveFiles, _fileTarget.MaxArchiveDays, fileWildcardStartIndex, fileWildcardEndIndex, parseArchiveSequenceNo, excludeFileName))
                {
                    oldFilesDeleted = true;
                    DeleteOldArchiveFile(cleanupFileInfo.FullName, archiveCleanupReason);
                }

                return oldFilesDeleted;
            }
            catch (Exception exception)
            {
                InternalLogger.Warn(exception, "{0}: Failed to cleanup archive folder: {1}  {2}", _fileTarget, fileDirectory, fileWildcard);
                if (exception.MustBeRethrown(_fileTarget))
                    throw;
            }

            return false;
        }

        protected static bool HasDigits(string filePath)
        {
            return Path.GetFileNameWithoutExtension(filePath).Any(c => char.IsDigit(c));
        }

        /// <summary>
        /// Keeps the active file and its rolled files, which are named 'filename' + ArchiveSuffixFormat + '.ext'
        /// </summary>
        protected FileInfo[] FilterRollingFiles(FileInfo[] fileInfos, string fileName)
        {
            var archiveSuffixFormat = _fileTarget.ArchiveSuffixFormat;
            var placeholderIndex = archiveSuffixFormat.IndexOf('{');
            if (placeholderIndex <= 0)
                return fileInfos;   // No separator before the sequence number, so cannot tell the files apart

            // Same filename-stem and character-replacement as FileTarget.BuildFullFilePath
            var fileStem = fileName.Substring(0, fileName.Length - Path.GetExtension(fileName).Length);
            // The extra digit protects a trailing period, which Path.GetFullPath removes on Windows
            var rollingFileName = Path.GetFileName(FileTarget.CleanFullFilePath(fileStem + archiveSuffixFormat.Substring(0, placeholderIndex) + "0"));
            var rollingFilePrefix = rollingFileName.Substring(0, rollingFileName.Length - 1);
            return fileInfos.Where(f => f.Name.StartsWith(rollingFilePrefix, StringComparison.OrdinalIgnoreCase) || string.Equals(f.Name, fileName, StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        private int ResolveMaxArchiveFiles(bool initialFileOpen)
        {
            if (initialFileOpen)
            {
                if (_fileTarget.DeleteOldFileOnStartup)
                    return 0;

                if (!_fileTarget.ArchiveOldFileOnStartup)
                    return _fileTarget.MaxArchiveFiles;
            }

            var maxArchiveFiles = _fileTarget.MaxArchiveFiles;
            return maxArchiveFiles > 0 ? maxArchiveFiles - 1 : maxArchiveFiles;
        }

        protected static int? GetMaxArchiveSequenceNo(FileInfo[] fileInfos, int fileWildcardStartIndex, int fileWildcardEndIndex)
        {
            return FileInfoDateTime.ScanFileNamesForMaxSequenceNo(fileInfos, fileWildcardStartIndex, fileWildcardEndIndex);
        }

        private
#if !NETFRAMEWORK
        readonly
#endif
        struct FileInfoDateTime : IComparer<FileInfoDateTime>
        {
            public FileInfo FileInfo { get; }
            public DateTime FileCreatedTimeUtc { get; }
            public int? ArchiveSequenceNumber { get; }

            public FileInfoDateTime(FileInfo fileInfo, DateTime fileCreatedTimeUtc, int? archiveSequenceNumber = null)
            {
                FileInfo = fileInfo;
                ArchiveSequenceNumber = archiveSequenceNumber;
                FileCreatedTimeUtc = fileCreatedTimeUtc;
            }

            public int Compare(FileInfoDateTime x, FileInfoDateTime y)
            {
                if (x.ArchiveSequenceNumber.HasValue && y.ArchiveSequenceNumber.HasValue)
                {
                    return x.ArchiveSequenceNumber.Value.CompareTo(y.ArchiveSequenceNumber.Value);
                }
                else if (x.FileCreatedTimeUtc.Date == y.FileCreatedTimeUtc.Date)
                {
                    return NaturalStringComparer(x.FileInfo.Name, y.FileInfo.Name);
                }
                else
                {
                    return x.FileCreatedTimeUtc.CompareTo(y.FileCreatedTimeUtc);
                }
            }

            /// <summary>
            /// With NET10 there is CompareOptions.NumericOrdering (But not supported on all operating systems)
            /// </summary>
            private static int NaturalStringComparer(string x, string y)
            {
                if (x is null || y is null || x.Length == y.Length)
                    return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);

                int x_pos = 0;
                int y_pos = 0;

                while (x_pos < x.Length && y_pos < y.Length)
                {
                    char x_chr = x[x_pos];
                    char y_chr = y[y_pos];

                    if (char.IsDigit(x_chr) && char.IsDigit(y_chr))
                    {
                        int cmp = NaturalStringCompareNumericBlocks(x, ref x_pos, y, ref y_pos);
                        if (cmp != 0)
                            return cmp;

                        continue;   // If all digits equal, continue comparing after numeric blocks
                    }

                    // Non-digit comparison (case-insensitive, ordinal)
                    if (x_chr != y_chr)
                    {
                        int cmp = char.ToUpperInvariant(x_chr).CompareTo(char.ToUpperInvariant(y_chr));
                        if (cmp != 0)
                            return cmp;
                    }

                    x_pos++;
                    y_pos++;
                }

                return x.Length.CompareTo(y.Length);
            }

            private static int NaturalStringCompareNumericBlocks(string x, ref int x_pos, string y, ref int y_pos)
            {
                // Skip leading zeros
                while (x_pos < x.Length && x[x_pos] == '0') x_pos++;
                while (y_pos < y.Length && y[y_pos] == '0') y_pos++;

                int x_digit_start = x_pos;
                int y_digit_start = y_pos;
                while (x_pos < x.Length && char.IsDigit(x[x_pos])) x_pos++;
                while (y_pos < y.Length && char.IsDigit(y[y_pos])) y_pos++;

                int x_digit_len = x_pos - x_digit_start;
                int y_digit_len = y_pos - y_digit_start;

                // If different length, longer wins
                if (x_digit_len != y_digit_len)
                    return x_digit_len.CompareTo(y_digit_len);

                // Same length, compare digit by digit (Handle very large numbers)
                for (int i = 0; i < x_digit_len; i++)
                {
                    int cmp = x[x_digit_start + i].CompareTo(y[y_digit_start + i]);
                    if (cmp != 0)
                        return cmp;
                }

                return 0;
            }

            public override string ToString()
            {
                return FileInfo.Name;
            }

            public static int? ScanFileNamesForMaxSequenceNo(FileInfo[] fileInfos, int fileWildcardStartIndex, int fileWildcardEndIndex)
            {
                int? maxArchiveSequenceNo = null;
                if (fileWildcardStartIndex < 0)
                    return default(int?);

                foreach (var fileInfo in fileInfos)
                {
                    var archiveFileName = fileInfo.Name;

                    if (ExcludeFileName(archiveFileName, fileWildcardStartIndex, fileWildcardEndIndex, null))
                        continue;

                    if (TryParseStartSequenceNumber(archiveFileName, fileWildcardStartIndex, fileWildcardEndIndex, out var archiveSequenceNo))
                    {
                        if (!maxArchiveSequenceNo.HasValue || archiveSequenceNo > maxArchiveSequenceNo.Value)
                            maxArchiveSequenceNo = archiveSequenceNo;
                    }
                }

                return maxArchiveSequenceNo;
            }

            /// <summary>
            /// - Only strict scan for sequence-number (GetTodaysArchiveFiles) when having input "fileLastWriteTime"
            ///     - Expect optional DateTime-part to be "sortable" (when missing birthtime)
            ///         - Trim away sequencer-number, so not part of sorting
            ///     - Use DateTime part from FileSystem for ordering by Date-only, and sort by FileName
            /// </summary>
            public static IEnumerable<FileInfo> CleanupFiles(FileInfo[] fileInfos, int maxArchiveFiles, int maxArchiveDays, int fileWildcardStartIndex, int fileWildcardEndIndex, bool parseArchiveSequenceNo, string? excludeFileName = null)
            {
                if (fileInfos.Length == 1)
                {
                    var archiveFileName = fileInfos[0].Name;
                    if (ExcludeFileName(archiveFileName, fileWildcardStartIndex, fileWildcardEndIndex, excludeFileName))
                    {
                        yield break;
                    }
                    else if (maxArchiveFiles == 0)
                    {
                        yield return fileInfos[0];
                        yield break;
                    }
                }

                var fileInfoDates = new List<FileInfoDateTime>(fileInfos.Length);
                foreach (var fileInfo in fileInfos)
                {
                    var archiveFileName = fileInfo.Name;
                    if (ExcludeFileName(archiveFileName, fileWildcardStartIndex, fileWildcardEndIndex, excludeFileName))
                        continue;

                    var fileCreatedTimeUtc = FileInfoHelper.LookupValidFileCreationTimeUtc(fileInfo);
                    if (parseArchiveSequenceNo && TryParseStartSequenceNumber(archiveFileName, fileWildcardStartIndex, fileWildcardEndIndex, out var archiveSequenceNo))
                        fileInfoDates.Add(new FileInfoDateTime(fileInfo, fileCreatedTimeUtc, archiveSequenceNo));
                    else
                        fileInfoDates.Add(new FileInfoDateTime(fileInfo, fileCreatedTimeUtc));
                }
                fileInfoDates.Sort((x, y) => x.Compare(x, y));

                for (int i = 0; i < fileInfoDates.Count; i++)
                {
                    if (ShouldDeleteFile(fileInfoDates[i], fileInfoDates.Count - i, maxArchiveFiles, maxArchiveDays))
                    {
                        yield return fileInfoDates[i].FileInfo;
                    }
                    else
                    {
                        yield break;
                    }
                }
            }

            private static bool ExcludeFileName(string archiveFileName, int fileWildcardStartIndex, int fileWildcardEndIndex, string? excludeFileName)
            {
                if (fileWildcardStartIndex >= 0 && fileWildcardEndIndex > 0)
                {
                    for (int i = fileWildcardStartIndex; i <= archiveFileName.Length - fileWildcardEndIndex; ++i)
                    {
                        if (char.IsLetter(archiveFileName[i]) || char.IsSurrogate(archiveFileName[i]))
                            return true;
                    }
                }

                if (excludeFileName is null)
                    return false;
                else
                    return string.Equals(archiveFileName, excludeFileName, StringComparison.OrdinalIgnoreCase);
            }

            private static bool ShouldDeleteFile(FileInfoDateTime existingArchiveFile, int remainingFileCount, int maxArchiveFiles, int maxArchiveDays)
            {
                if (maxArchiveFiles >= 0 && remainingFileCount > maxArchiveFiles)
                    return true;

                if (maxArchiveDays > 0)
                {
                    var currentDate = NLog.Time.TimeSource.Current.Time.Date;
                    var fileCreatedDate = NLog.Time.TimeSource.Current.FromSystemTime(existingArchiveFile.FileCreatedTimeUtc);
                    var fileAgeDays = (currentDate - fileCreatedDate.Date).TotalDays;
                    if (fileAgeDays > maxArchiveDays)
                    {
                        InternalLogger.Debug("FileTarget: Archive cleanup found old file: {0} , Age={1} days, FileCreated={2:u}, CurrentDate={3:u}", existingArchiveFile.FileInfo.FullName, Math.Round(fileAgeDays, 1), fileCreatedDate, currentDate);
                        return true;
                    }
                }

                return false;
            }

            private static bool TryParseStartSequenceNumber(string archiveFileName, int fileWildcardStartIndex, int fileWildcardEndIndex, out int archiveSequenceNo)
            {
                int? parsedSequenceNo = null;
                bool foundSequenceNo = false;
                if (fileWildcardStartIndex < 0 || fileWildcardEndIndex <= 0)
                {
                    archiveSequenceNo = 0;
                    return false;
                }

                for (int i = fileWildcardStartIndex; i <= archiveFileName.Length - fileWildcardEndIndex; ++i)
                {
                    char chr = archiveFileName[i];
                    if (!char.IsDigit(chr))
                    {
                        foundSequenceNo = parsedSequenceNo.HasValue;
                        continue;
                    }
                    else if (foundSequenceNo)
                    {
                        archiveSequenceNo = 0;
                        return false;   // Abort bonus sequence-number found, so cannot trust anything
                    }

                    parsedSequenceNo = parsedSequenceNo > 0 ? parsedSequenceNo * 10 : 0;
                    parsedSequenceNo += (chr - '0');
                }
                archiveSequenceNo = parsedSequenceNo ?? 0;
                return parsedSequenceNo.HasValue;
            }
        }

        private static string GetDeleteOldFileNameWildcard(string filepath)
        {
            var filename = Path.GetFileNameWithoutExtension(filepath) ?? string.Empty;
            var fileext = Path.GetExtension(filepath) ?? string.Empty;
            if (string.IsNullOrEmpty(filename) && string.IsNullOrEmpty(fileext))
                return string.Empty;

            int lastStart = 0;
            int lastLength = 0;
            int currentLength = 0;
            int currentStart = 0;
            bool hasDigit = false;
            for (int i = 0; i < filename.Length; ++i)
            {
                if (!char.IsLetter(filename[i]))
                {
                    hasDigit = hasDigit || char.IsDigit(filename[i]);
                    if (hasDigit)
                    {
                        if (currentLength == 0)
                            currentStart = i;
                        ++currentLength;
                    }
                }
                else
                {
                    if (currentLength != 0)
                    {
                        if (lastLength <= currentLength)
                        {
                            lastStart = currentStart;
                            lastLength = currentLength;
                        }
                        currentLength = 0;
                    }
                    hasDigit = false;
                }
            }

            if (lastLength < currentLength)
            {
                lastStart = currentStart;
                lastLength = currentLength;
            }

            if (lastLength > 0)
            {
                var prefix = filename.Substring(0, lastStart);
                var suffix = filename.Substring(lastStart + lastLength);
                return string.IsNullOrEmpty(suffix) ? string.Concat(prefix, "*", fileext) : string.Concat(prefix, "*", suffix, "*", fileext);
            }

            return string.Concat(filename, "*", fileext);
        }

        protected bool DeleteOldArchiveFile(string filepath, string archiveCleanupReason)
        {
            for (int i = 1; i <= 3; ++i)
            {
                try
                {
                    InternalLogger.Info("{0}: Cleanup file archive {1}. Delete file: '{2}'", _fileTarget, archiveCleanupReason, filepath);
                    _fileTarget.CloseOpenFileBeforeArchiveFileDelete(filepath);

                    File.Delete(filepath);
                    return true;
                }
                catch (DirectoryNotFoundException ex)
                {
                    InternalLogger.Debug(ex, "{0}: Failed to delete old file as directory not found: '{1}'", _fileTarget, filepath);
                    return true;
                }
                catch (FileNotFoundException ex)
                {
                    InternalLogger.Debug(ex, "{0}: Failed to delete old file as file not found: '{1}'", _fileTarget, filepath);
                    return true;
                }
                catch (IOException ex)
                {
                    InternalLogger.Debug(ex, "{0}: Failed to delete old file, maybe file is locked: '{1}'", _fileTarget, filepath);
                    if (!File.Exists(filepath))
                        return true;
                    if (i >= 3 && ex.MustBeRethrown(_fileTarget))
                        throw;
                }
                catch (UnauthorizedAccessException ex)
                {
#if NET35
                    var hResult = 0;
#else
                    var hResult = ex.HResult;
#endif
                    InternalLogger.Debug(ex, "{0}: Failed to delete old file HResult=0x{1:X8}, maybe file is locked: '{2}'", _fileTarget, hResult, filepath);
                    if (!File.Exists(filepath))
                        return true;

                    return false;
                }
                catch (Exception ex)
                {
                    InternalLogger.Warn(ex, "{0}: Failed to delete old archive file: '{1}'", _fileTarget, filepath);
                    if (ex.MustBeRethrown(_fileTarget))
                        throw;

                    return false;
                }

                Thread.Sleep(i * 10);
            }
            return false;
        }

        protected void FixWindowsFileSystemTunneling(string newFilePath)
        {
            try
            {
                if (PlatformDetector.IsWin32 && !File.Exists(newFilePath))
                {
                    // Set the file's creation time to avoid being thwarted by Windows FileSystem Tunneling capabilities (https://support.microsoft.com/en-us/kb/172190).
                    File.Create(newFilePath).Dispose();
                    File.SetCreationTimeUtc(newFilePath, DateTime.UtcNow);
                }
            }
            catch (Exception ex)
            {
                InternalLogger.Debug(ex, "{0}: Failed to refresh CreationTimeUtc for file: {1}", _fileTarget, newFilePath);
            }
        }
    }
}
