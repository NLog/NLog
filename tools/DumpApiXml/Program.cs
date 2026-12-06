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

using System;
using System.IO;

var builder = new DumpApiXml.DocFileBuilder();

try
{
    var exitCode = ParseArguments(builder, args, out string outputFile);
    if (exitCode.HasValue)
    {
        return exitCode.Value;
    }

    if (outputFile == null)
    {
        Usage();
        return 1;
    }

    LoadAssembliesFromOutputDir(builder);

    outputFile = Path.GetFullPath(outputFile);
    Console.WriteLine("Generating '{0}'...", outputFile);
    Directory.CreateDirectory(Path.GetDirectoryName(outputFile));
    builder.Build(outputFile);
    return 0;
}
catch (Exception ex)
{
    Console.WriteLine("ERROR: {0}", ex.ToString());
    return 1;
}

static int? ParseArguments(DumpApiXml.DocFileBuilder builder, string[] args, out string outputFile)
{
    outputFile = null;

    int argIndex = 0;
    while (argIndex < args.Length)
    {
        string arg = args[argIndex++];
        switch (arg)
        {
            case "-comments":
                builder.LoadComments(args[argIndex++]);
                break;

            case "-assembly":
                LoadAssemblyArgument(builder, args[argIndex++]);
                break;

            case "-nc":
                builder.DisableComments();
                break;

            case "-output":
                outputFile = args[argIndex++];
                break;

            case "-?":
                Usage();
                return 0;

            default:
                Console.WriteLine("Unknown option '{0}'", arg);
                Usage();
                return 1;
        }
    }

    return null;
}

static void LoadAssemblyArgument(DumpApiXml.DocFileBuilder builder, string assembly)
{
    if (!File.Exists(assembly))
    {
        Console.WriteLine("Assembly not found - {0}", Path.GetFullPath(assembly));
        return;
    }

    builder.LoadAssembly(assembly);
    string docpath = Path.ChangeExtension(assembly, ".xml");
    if (File.Exists(docpath))
    {
        builder.LoadComments(docpath);
    }
}

static void LoadAssembliesFromOutputDir(DumpApiXml.DocFileBuilder builder)
{
    var outputDir = Path.GetDirectoryName(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);
    if (string.IsNullOrEmpty(outputDir))
    {
        return;
    }

    var assemblyFiles = Directory.GetFiles(outputDir, "NLog*.dll");
    Console.WriteLine("Detected {0} assemblies in folder: {1}", assemblyFiles.Length, outputDir);

    foreach (var assembly in assemblyFiles)
    {
        if (assembly.EndsWith("NLog.dll", StringComparison.OrdinalIgnoreCase))
            continue;

        TryLoadAssemblyWithComments(builder, assembly);
    }
}

static void TryLoadAssemblyWithComments(DumpApiXml.DocFileBuilder builder, string assembly)
{
    try
    {
        builder.LoadAssembly(assembly);
        string docpath = Path.ChangeExtension(assembly, ".xml");
        if (File.Exists(docpath))
        {
            builder.LoadComments(docpath);
            Console.WriteLine("Loaded assembly with XML-docs: {0}", Path.GetFileName(assembly));
        }
        else
        {
            Console.WriteLine("Loaded assembly without XML-docs: {0}", Path.GetFileName(assembly));
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine("Failed loading assembly {0} - {1}", Path.GetFullPath(assembly), ex);
    }
}

static void Usage()
{
    Console.WriteLine("DumpApiXml [-comments commentFile.xml]+ [-assembly assembly.dll] -output file.xml");
}
