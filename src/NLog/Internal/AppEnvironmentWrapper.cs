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

namespace NLog.Internal.Fakeables
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Text;
    using NLog.Common;
    using NLog.Config;

    internal sealed class AppEnvironmentWrapper : IAppEnvironment
    {
        const string LongUNCPrefix = @"\\?\UNC\";

        private string? _entryAssemblyLocation;
        private string? _entryAssemblyFileName;
        private string? _currentProcessFilePath;
        private string? _currentProcessBaseName;
        private string? _appDomainBaseDirectory;
        private string? _appDomainConfigFile;
        private string? _appDomainFriendlyName;
        private IEnumerable<string>? _appDomainPrivateBinPath;
        private int? _appDomainId;
        private int? _currentProcessId;

        /// <inheritdoc/>
        public string EntryAssemblyLocation => _entryAssemblyLocation ?? (_entryAssemblyLocation = LookupEntryAssemblyLocation());
        /// <inheritdoc/>
        public string EntryAssemblyFileName => _entryAssemblyFileName ?? (_entryAssemblyFileName = LookupEntryAssemblyFileName() ?? (CurrentProcessBaseName + ".dll"));
        /// <inheritdoc/>
        public string CurrentProcessFilePath => _currentProcessFilePath ?? (_currentProcessFilePath = LookupCurrentProcessFilePathWithFallback());
        /// <inheritdoc/>
        public string CurrentProcessBaseName => _currentProcessBaseName ?? (_currentProcessBaseName = LookupCurrentProcessNameWithFallback() ?? $"Unknown_ProcessId_{CurrentProcessId}");
        /// <inheritdoc/>
        public int CurrentProcessId => _currentProcessId ?? (_currentProcessId = LookupCurrentProcessIdWithFallback()).Value;
        /// <inheritdoc/>
        public string AppDomainBaseDirectory => _appDomainBaseDirectory ?? (_appDomainBaseDirectory = LookupAppDomainBaseDirectory());
        /// <inheritdoc/>
        public string AppDomainConfigurationFile => _appDomainConfigFile ?? (_appDomainConfigFile = LookupAppDomainConfigFileSafe());
        /// <inheritdoc/>
        public string AppDomainFriendlyName => _appDomainFriendlyName ?? (_appDomainFriendlyName = LookupAppDomainFriendlyName() ?? CurrentProcessBaseName);
        /// <inheritdoc/>
        public int AppDomainId => _appDomainId ?? (_appDomainId = AppDomain.CurrentDomain.Id).Value;
        /// <inheritdoc/>
        public IEnumerable<string> AppDomainPrivateBinPath => _appDomainPrivateBinPath ?? (_appDomainPrivateBinPath = LookupAppDomainPrivateBinPathSafe());
        /// <inheritdoc/>
        public IEnumerable<System.Reflection.Assembly> GetAppDomainRuntimeAssemblies() => AppDomain.CurrentDomain.GetAssemblies() ?? ArrayHelper.Empty<System.Reflection.Assembly>();
        /// <inheritdoc/>
        public event EventHandler ProcessExit
        {
            add
            {
                AppDomain.CurrentDomain.ProcessExit += value;
                AppDomain.CurrentDomain.DomainUnload += value;
            }
            remove
            {
                AppDomain.CurrentDomain.DomainUnload -= value;
                AppDomain.CurrentDomain.ProcessExit -= value;
            }
        }

        /// <inheritdoc/>
        public string UserTempFilePath => Path.GetTempPath();

        /// <inheritdoc/>
        public bool FileExists(string path)
        {
            return File.Exists(path);
        }

        public TextReader LoadTextFile(string path)
        {
            var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            try
            {
                var encoding = LookupXmlDeclarationEncoding(fileStream) ?? Encoding.UTF8;
                fileStream.Position = 0;
                return new StreamReader(fileStream, encoding, detectEncodingFromByteOrderMarks: true);
            }
            catch
            {
                fileStream.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Lookup encoding from the XML declaration, ex. <c>&lt;?xml version="1.0" encoding="iso-8859-1"?&gt;</c>
        /// </summary>
        /// <returns><see langword="null"/> when no usable encoding has been declared</returns>
        private static Encoding? LookupXmlDeclarationEncoding(Stream stream)
        {
            var buffer = new byte[256];
            int length = 0;
            int bytesRead;
            while (length < buffer.Length && (bytesRead = stream.Read(buffer, length, buffer.Length - length)) > 0)
                length += bytesRead;

            // The XML declaration must be the very first characters, so files with byte-order-mark are skipped
            var header = Encoding.ASCII.GetString(buffer, 0, length);
            var hasXmlDeclaration = header.StartsWith("<?xml", StringComparison.Ordinal) && header.Length > 5 && char.IsWhiteSpace(header[5]);
            var headerLength = hasXmlDeclaration ? header.IndexOf("?>", StringComparison.Ordinal) : -1;
            if (headerLength < 0)
                return null;

            header = header.Substring(0, headerLength + 2);

            string? encodingName = null;

            try
            {
                new XmlParser(header + "<nlog/>").TryReadProcessingInstructions(out var xmlDeclaration);
                encodingName = xmlDeclaration?[0].Attributes.FirstOrDefault(attrib => attrib.Key == "encoding").Value;
                if (encodingName is null || StringHelpers.IsNullOrWhiteSpace(encodingName))
                    return null;

                // Ignore encodings that cannot match the bytes just read, ex. "utf-16" for a file saved as utf-8
                var encoding = Encoding.GetEncoding(encodingName);
                if (encoding.CodePage == Encoding.ASCII.CodePage)
                    return null;    // UTF-8 reads the same characters, and also handles any non-ASCII characters

                return encoding.GetString(buffer, 0, header.Length) == header ? encoding : null;
            }
            catch (XmlParserException)
            {
                return null;    // Reported when parsing the actual document
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            {
                InternalLogger.Warn(ex, "Unknown encoding '{0}' in XML declaration. Fallback to UTF-8", encodingName);
                return null;
            }
        }

        /// <summary>
        /// Long UNC paths does not allow relative-path-logic using '..', and also cannot be loaded into Uri by XmlReader
        /// </summary>
        internal static string FixFilePathWithLongUNC(string filepath)
        {
            if (!string.IsNullOrEmpty(filepath) && filepath.StartsWith(LongUNCPrefix, StringComparison.Ordinal) && filepath.Length < 260)
            {
                // Workaround .NET 9 regression returning long-form UNC
                // path from AppDomain.CurrentDomain.BaseDirectory
                // https://github.com/dotnet/runtime/issues/109846
                filepath = @"\\" + filepath.Substring(LongUNCPrefix.Length);
            }
            return filepath;
        }

        private static string LookupAppDomainBaseDirectory()
        {
            try
            {
                return AppDomain.CurrentDomain.BaseDirectory ?? string.Empty;
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug(ex, "AppDomain.BaseDirectory Failed");
                return string.Empty;
            }
        }

        private static string[] LookupAppDomainPrivateBinPathSafe()
        {
            try
            {
                return LookupAppDomainPrivateBinPath(); // Bonus try-catch when loading NLog for .NET Framework in .NET Core
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug(ex, "AppDomain.CurrentDomain.SetupInformation.PrivateBinPath Failed");
                return ArrayHelper.Empty<string>();
            }
        }

        private static string[] LookupAppDomainPrivateBinPath()
        {
            try
            {
#if NETFRAMEWORK
                string privateBinPath = AppDomain.CurrentDomain.SetupInformation.PrivateBinPath;
                return string.IsNullOrEmpty(privateBinPath)
                                        ? ArrayHelper.Empty<string>()
                                        : privateBinPath.SplitAndTrimTokens(';');
#else
                return ArrayHelper.Empty<string>();
#endif
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug(ex, "AppDomain.CurrentDomain.SetupInformation.PrivateBinPath Failed");
                return ArrayHelper.Empty<string>();
            }
        }

        private static string LookupAppDomainConfigFileSafe()
        {
            try
            {
                return LookupAppDomainConfigFile(); // Bonus try-catch when loading NLog for .NET Framework in .NET Core
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug(ex, "AppDomain.SetupInformation.ConfigurationFile Failed");
                return string.Empty;
            }
        }

        private static string LookupAppDomainConfigFile()
        {
            try
            {
#if NETFRAMEWORK
                return AppDomain.CurrentDomain.SetupInformation.ConfigurationFile ?? string.Empty;
#else
                return string.Empty;
#endif
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug(ex, "AppDomain.SetupInformation.ConfigurationFile Failed");
                return string.Empty;
            }
        }

        private static string? LookupAppDomainFriendlyName()
        {
            try
            {
                var friendlyName = AppDomain.CurrentDomain.FriendlyName;
                if (string.IsNullOrEmpty(friendlyName))
                    friendlyName = LookupEntryAssemblyFriendlyName();
                return string.IsNullOrEmpty(friendlyName) ? null : friendlyName;
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug(ex, "AppDomain.FriendlyName Failed");
                return LookupEntryAssemblyFriendlyName();
            }
        }

        private static string? LookupEntryAssemblyFriendlyName()
        {
            try
            {
                var fileName = LookupEntryAssemblyFileName();
                if (string.IsNullOrEmpty(fileName))
                    return null;

                var friendlyName = Path.GetFileNameWithoutExtension(fileName);
                return string.IsNullOrEmpty(friendlyName) ? fileName : friendlyName;
            }
            catch
            {
                return null;
            }
        }

        private static string LookupEntryAssemblyLocation()
        {
            var entryAssembly = System.Reflection.Assembly.GetEntryAssembly();
            var entryLocation = AssemblyHelpers.GetAssemblyFileLocation(entryAssembly);
            if (!string.IsNullOrEmpty(entryLocation))
                return Path.GetDirectoryName(entryLocation) ?? string.Empty;
            else
                return string.Empty;
        }

        private static string? LookupEntryAssemblyFileName()
        {
            try
            {
                var entryAssembly = System.Reflection.Assembly.GetEntryAssembly();
                var entryLocation = AssemblyHelpers.GetAssemblyFileLocation(entryAssembly);
                if (!string.IsNullOrEmpty(entryLocation))
                    return Path.GetFileName(entryLocation);

                // Fallback to the Assembly-Name when unable to extract FileName from Location
                var assemblyName = entryAssembly?.GetName()?.Name;
                if (!string.IsNullOrEmpty(assemblyName))
                    return assemblyName + ".dll";
                else
                    return null;
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug("LookupEntryAssemblyFileName Failed - {0}", ex.Message);
                return null;
            }
        }

        private static string LookupCurrentProcessFilePathWithFallback()
        {
            try
            {
                var processFilePath = LookupCurrentProcessFilePath();
                if (string.IsNullOrEmpty(processFilePath))
                    processFilePath = LookupCurrentProcessFilePathNative();
                return processFilePath ?? string.Empty;
            }
            catch (Exception ex)
            {
                // May throw a SecurityException if running from an IIS app. pool process (Cannot compile method)
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug("LookupCurrentProcessFilePath Failed - {0}", ex.Message);
                return LookupCurrentProcessFilePathNative();
            }
        }

        private static string? LookupCurrentProcessFilePath()
        {
            try
            {
                var currentProcess = Process.GetCurrentProcess();
                var currentProcessPath = currentProcess?.MainModule?.FileName;
                return !string.IsNullOrEmpty(currentProcessPath) ? currentProcessPath : null;
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                // May throw a SecurityException or Access Denied when running from an IIS app. pool process
                InternalLogger.Debug("LookupCurrentProcessFilePath Managed Failed - {0}", ex.Message);
                return null;
            }
        }

        private static int LookupCurrentProcessIdWithFallback()
        {
            try
            {
                var processId = LookupCurrentProcessId();
                return processId ?? LookupCurrentProcessIdNative();
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                // May throw a SecurityException if running from an IIS app. pool process (Cannot compile method)
                InternalLogger.Debug("LookupCurrentProcessId Failed - {0}", ex.Message);
                return LookupCurrentProcessIdNative();
            }
        }

        private static int? LookupCurrentProcessId()
        {
            try
            {
                var currentProcess = Process.GetCurrentProcess();
                return currentProcess?.Id;
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                // May throw a SecurityException or Access Denied when running from an IIS app. pool process
                InternalLogger.Debug("LookupCurrentProcessId Managed Failed - {0}", ex.Message);
                return null;
            }
        }

        private static string? LookupCurrentProcessNameWithFallback()
        {
            try
            {
                var processName = LookupCurrentProcessName();
                if (!string.IsNullOrEmpty(processName))
                {
                    if (string.Equals(processName, "dotnet", StringComparison.OrdinalIgnoreCase))
                    {
                        var appDomainFriendlyName = LookupAppDomainFriendlyName();
                        if (!string.IsNullOrEmpty(appDomainFriendlyName))
                            return appDomainFriendlyName;
                    }
                    return processName;
                }

                var currentProcessFilePath = LookupCurrentProcessFilePathWithFallback();
                if (!string.IsNullOrEmpty(currentProcessFilePath))
                {
                    processName = Path.GetFileNameWithoutExtension(currentProcessFilePath);
                    if (!string.IsNullOrEmpty(processName))
                        return processName;
                }

                processName = LookupEntryAssemblyFriendlyName();
                if (!string.IsNullOrEmpty(processName))
                    return processName;

                return null;
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                // May throw a SecurityException if running from an IIS app. pool process (Cannot compile method)
                InternalLogger.Debug("LookupCurrentProcessName Failed - {0}", ex.Message);
                var filePath = LookupCurrentProcessFilePathNative();
                if (!string.IsNullOrEmpty(filePath))
                {
                    filePath = Path.GetFileNameWithoutExtension(filePath);
                    return string.IsNullOrEmpty(filePath) ? null : filePath;
                }
                var processName = LookupEntryAssemblyFriendlyName();
                return string.IsNullOrEmpty(processName) ? null : processName;
            }
        }

        private static string? LookupCurrentProcessName()
        {
            try
            {
                var currentProcess = Process.GetCurrentProcess();
                var currentProcessName = currentProcess?.ProcessName;
                if (!string.IsNullOrEmpty(currentProcessName))
                    return currentProcessName;
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug("LookupCurrentProcessName Managed Failed - {0}", ex.Message);
            }

            return null;
        }

#if NETFRAMEWORK
        private static string LookupCurrentProcessFilePathNative()
        {
            try
            {
                if (!PlatformDetector.IsWin32)
                    return string.Empty;

                return LookupCurrentProcessFilePathWin32();
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug("LookupCurrentProcessFilePath Native Failed - {0}", ex.Message);
                return string.Empty;
            }
        }

        [System.Security.SecuritySafeCritical]
        private static string LookupCurrentProcessFilePathWin32()
        {
            try
            {
                var sb = new System.Text.StringBuilder(512);
                if (0 == NativeMethods.GetModuleFileName(IntPtr.Zero, sb, sb.Capacity))
                {
                    throw new InvalidOperationException("Cannot determine program name.");
                }

                return sb.ToString();
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug("LookupCurrentProcessFilePath Win32 Failed - {0}", ex.Message);
                return string.Empty;
            }
        }

        private static int LookupCurrentProcessIdNative()
        {
            try
            {
                if (!PlatformDetector.IsWin32)
                    return 0;

                return LookupCurrentProcessIdWin32();
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug("LookupCurrentProcessId Native Failed - {0}", ex.Message);
                return 0;
            }
        }

        [System.Security.SecuritySafeCritical]
        private static int LookupCurrentProcessIdWin32()
        {
            try
            {
                return NativeMethods.GetCurrentProcessId();
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug("LookupCurrentProcessId Win32 Failed - {0}", ex.Message);
                return 0;
            }
        }
#else
        private static string LookupCurrentProcessFilePathNative()
        {
            return string.Empty;
        }

        private static int LookupCurrentProcessIdNative()
        {
            return 0;
        }
#endif
    }
}
