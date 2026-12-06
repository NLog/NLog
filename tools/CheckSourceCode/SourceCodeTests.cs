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

using System.Text.RegularExpressions;

namespace NLog.SourceCodeTests;

public sealed partial class SourceCodeTests
{
    [GeneratedRegex(
        @"^\s+(public |abstract |sealed |static |partial |internal )*\s*(class|interface|struct|enum)\s+(?<className>\w+)\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClassNameRegex();

    [GeneratedRegex(
        @"^    (public |internal )delegate .*\b(?<delegateType>\w+)\(",
        RegexOptions.CultureInvariant)]
    private static partial Regex DelegateTypeRegex();
    private static readonly string[] DirectoriesToVerify = ["src", "tests"];
    private static readonly HashSet<string> FileNamesToIgnore =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "AssemblyInfo.cs",
        "AssemblyBuildInfo.cs",
        "GlobalSuppressions.cs",
        "CompilerAttributes.cs",
        "Logger-generated.cs",
        "ExtensionAttribute.cs",
        "NUnitAdapter.cs",
        "LocalizableAttribute.cs",
        "Annotations.cs"
    ];

    private readonly string _rootDirectory;
    private readonly string[] _licenseLines;

    public SourceCodeTests()
    {
        _rootDirectory = FindRootDirectory(AppContext.BaseDirectory);
        _licenseLines = File.ReadAllLines(Path.Combine(_rootDirectory, "LICENSE.txt"));
    }

    public bool VerifyFileHeaders()
    {
        var missing = DirectoriesToVerify
            .SelectMany(directory => Directory.EnumerateFiles(
                Path.Combine(_rootDirectory, directory), "*.cs", SearchOption.AllDirectories))
            .Where(file => !ShouldIgnoreFileForVerify(file))
            .Where(file => !VerifyFileHeader(file))
            .ToList();

        return ReportErrors(missing, "Missing source file headers.");
    }

    public bool VerifyNamespacesAndClassNames()
    {
        var errors = new List<string>();
        foreach (var directory in DirectoriesToVerify)
        {
            VerifyClassNames(Path.Combine(_rootDirectory, directory), errors);
        }

        return ReportErrors(errors, "Class name does not match the file name.");
    }

    private static string FindRootDirectory(string startDirectory)
    {
        for (var directory = new DirectoryInfo(startDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "LICENSE.txt")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not find the repository root containing LICENSE.txt from '{startDirectory}'.");
    }

    private static bool ShouldIgnoreFileForVerify(string filePath)
    {
        var baseName = Path.GetFileName(filePath);
        return FileNamesToIgnore.Contains(baseName)
            || baseName.Contains(".xaml", StringComparison.OrdinalIgnoreCase)
            || baseName.Contains(".g.", StringComparison.OrdinalIgnoreCase)
            || baseName.Contains(".designer.", StringComparison.OrdinalIgnoreCase);
    }

    private bool VerifyFileHeader(string filePath)
    {
        if (FileInObjFolder(filePath))
        {
            return true;
        }

        using var lines = File.ReadLines(filePath).GetEnumerator();
        foreach (var licenseLine in _licenseLines)
        {
            if (!lines.MoveNext() || lines.Current != ("// " + licenseLine).TrimEnd())
            {
                return false;
            }
        }

        return true;
    }

    private static bool FileInObjFolder(string path)
    {
        return path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Contains("obj", StringComparer.OrdinalIgnoreCase);
    }

    private static void VerifyClassNames(string path, List<string> errors)
    {
        if (FileInObjFolder(path))
        {
            return;
        }

        foreach (var filePath in Directory.EnumerateFiles(path, "*.cs"))
        {
            if (ShouldIgnoreFileForVerify(filePath))
            {
                continue;
            }

            var expectedClassName = Path.GetFileNameWithoutExtension(filePath);
            var suffixIndex = expectedClassName.IndexOf('-');
            if (suffixIndex >= 0)
            {
                expectedClassName = expectedClassName[..suffixIndex];
            }

            var fileErrors = VerifySingleFile(filePath, expectedClassName);
            errors.AddRange(fileErrors.Select(errorMessage => $"{filePath}:{errorMessage}"));
        }

        foreach (var directory in Directory.EnumerateDirectories(path))
        {
            VerifyClassNames(directory, errors);
        }
    }

    private static IEnumerable<string> VerifySingleFile(string filePath, string expectedClassName)
    {
        if (filePath.EndsWith("nunit.cs", StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        var classNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(filePath))
        {
            var match = ClassNameRegex().Match(line);
            if (match.Success)
            {
                classNames.Add(match.Groups["className"].Value);
            }

            match = DelegateTypeRegex().Match(line);
            if (match.Success)
            {
                classNames.Add(match.Groups["delegateType"].Value);
            }
        }

        if (classNames.Count > 0 && !classNames.Contains(expectedClassName))
        {
            yield return $"Invalid class name. Expected '{expectedClassName}', actual: '{string.Join(",", classNames)}'";
        }
    }

    private static bool ReportErrors(List<string> errors, string globalErrorMessage)
    {
        if (errors.Count == 0)
        {
            return true;
        }

        Console.Error.WriteLine(
            $"{globalErrorMessage}{Environment.NewLine}{errors.Count} errors:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}");
        return false;
    }
}
