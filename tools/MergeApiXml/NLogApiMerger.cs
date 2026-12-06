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

namespace MergeApiXml
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Xml.Linq;

    public class NLogApiMerger
    {
        private readonly List<KeyValuePair<string, string>> releases = [];

        public XDocument Result { get; set; }

        public void AddRelease(string name, string baseDir)
        {
            if (Directory.Exists(baseDir))
            {
                releases.Add(new KeyValuePair<string, string>(name, baseDir));
            }
        }

        public void Merge()
        {
            var resultDoc = new XDocument(
                new XProcessingInstruction("xml-stylesheet", "type=\"text/xsl\" href=\"style.xsl\""),
                new XElement("types"));

            foreach (var kvp in releases)
            {
                string releaseName = kvp.Key;
                string basePath = kvp.Value;

                foreach (string frameworkDir in Directory.GetDirectories(basePath))
                {
                    string apiFile = Path.Combine(frameworkDir, "API/NLog.api");
                    if (File.Exists(apiFile))
                    {
                        string frameworkName = Path.GetFileName(frameworkDir);
                        Console.WriteLine("Loading {0}", apiFile);
                        XElement apiDoc = XElement.Load(apiFile);
                        FixWhitespace(apiDoc);
                        MergeApiFile(resultDoc.Root, apiDoc, releaseName, frameworkName);
                    }
                }
            }

            foreach (var typeElement in resultDoc.Root.Elements("type"))
            {
                SortProperties(typeElement);
            }

            Result = resultDoc;
        }

        private static void FixWhitespace(XElement xmlElement)
        {
            foreach (var node in xmlElement.DescendantNodes())
            {
                if (node is XElement el)
                {
                    FixWhitespace(el);
                    continue;
                }

                if (node is XText txt)
                {
                    txt.Value = FixWhitespace(txt.Value);
                }
            }
        }

        private static string FixWhitespace(string p)
        {
            p = p.Replace("\n", " ");
            p = p.Replace("\r", " ");
            string oldP = "";

            while (oldP != p)
            {
                oldP = p;
                p = p.Replace("  ", " ");
            }

            return p;
        }

        private static void SortProperties(XElement typeElement)
        {
            var propertyElements = typeElement.Elements("property").ToList();
            foreach (var prop in propertyElements)
            {
                prop.Remove();
            }

            propertyElements.Sort((p1, p2) =>
                {
                    string cat1 = (string)p1.Attribute("category") ?? "Other";
                    string cat2 = (string)p2.Attribute("category") ?? "Other";

                    int v1 = GetCategoryValue(cat1);
                    int v2 = GetCategoryValue(cat2);

                    if (v1 != v2)
                    {
                        return v1 - v2;
                    }

                    return string.Compare(cat1, cat2, StringComparison.OrdinalIgnoreCase);
                });

            typeElement.Add(propertyElements);
        }

        private static int GetCategoryValue(string categoryName)
        {
            return categoryName switch
            {
                "General Options" => 0,
                "Layout Options" => 10,
                _ => 100,
            };
        }

        private static void MergeApiFile(XElement resultDoc, XElement apiDoc, string releaseName, string frameworkName)
        {
            AddSupportedIn(resultDoc, releaseName, frameworkName);

            MergeTypes(resultDoc, releaseName, frameworkName, apiDoc);
        }

        private static void MergeTypes(XElement resultDoc, string releaseName, string frameworkName, XElement apiDoc)
        {
            foreach (var type in apiDoc.Elements("type"))
            {
                string kind = (string)type.Attribute("kind");
                string name = (string)type.Attribute("name");

                var mergedElement = resultDoc.Elements("type").SingleOrDefault(c => (string)c.Attribute("kind") == kind && string.Equals(name, (string)c.Attribute("name"), StringComparison.OrdinalIgnoreCase));
                if (mergedElement == null)
                {
                    Console.WriteLine("kind: {0} name: {1}", kind, name);
                    mergedElement = new XElement("type");
                    mergedElement.Add(new XAttribute("kind", kind));
                    mergedElement.Add(new XAttribute("name", name));
                    resultDoc.Add(mergedElement);
                }

                AddSupportedIn(mergedElement, releaseName, frameworkName);
                MergeDoc(mergedElement, type);
                MergeAttributes(mergedElement, type);
                MergeProperties(mergedElement, releaseName, frameworkName, type);
            }
        }

        private static void MergeAttributes(XElement mergedElement, XElement sourceElement)
        {
            foreach (var attrib in sourceElement.Attributes())
            {
                mergedElement.SetAttributeValue(attrib.Name, attrib.Value);
            }
        }

        private static void MergeDoc(XElement mergedElement, XElement sourceElement)
        {
            var oldDoc = mergedElement.Element("doc");
            var sourceDoc = sourceElement.Element("doc");
            if (oldDoc != null)
            {
                oldDoc.ReplaceWith(sourceDoc);
            }
            else
            {
                mergedElement.Add(sourceDoc);
            }
        }

        private static void MergeProperties(XElement mergedType, string releaseName, string frameworkName, XElement inputType)
        {
            foreach (var property in inputType.Elements("property"))
            {
                string name = (string)property.Attribute("name");
                var mergedProperty = mergedType.Elements("property").SingleOrDefault(c => string.Equals((string)c.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));
                if (mergedProperty == null)
                {
                    mergedProperty = new XElement("property", new XAttribute("name", name));
                    mergedType.Add(mergedProperty);
                }

                mergedProperty.SetAttributeValue("name", (string)property.Attribute("name"));

                AddSupportedIn(mergedProperty, releaseName, frameworkName);
                MergeDoc(mergedProperty, property);
                MergeAttributes(mergedProperty, property);
                MergeEnumValues(mergedProperty, releaseName, frameworkName, property);

                var elementType = property.Element("elementType");
                if (elementType != null)
                {
                    var mergedElementType = mergedProperty.Element("elementType");
                    if (mergedElementType == null)
                    {
                        mergedElementType = new XElement("elementType");
                        mergedProperty.Add(mergedElementType);
                    }

                    AddSupportedIn(mergedElementType, releaseName, frameworkName);
                    MergeAttributes(mergedElementType, elementType);
                    MergeProperties(mergedElementType, releaseName, frameworkName, elementType);
                }
            }
        }

        private static void MergeEnumValues(XElement mergedProperty, string releaseName, string frameworkName, XElement property)
        {
            foreach (var enumElement in property.Elements("enum"))
            {
                string enumName = (string)enumElement.Attribute("name");
                var mergedEnum = mergedProperty.Elements("enum").SingleOrDefault(c => (string)c.Attribute("name") == enumName);
                if (mergedEnum == null)
                {
                    mergedEnum = new XElement("enum");
                    mergedProperty.Add(mergedEnum);
                }

                AddSupportedIn(mergedEnum, releaseName, frameworkName);
                MergeDoc(mergedEnum, enumElement);
                MergeAttributes(mergedEnum, enumElement);
            }
        }

        private static void AddSupportedIn(XElement element, string releaseName, string frameworkName)
        {
            var supportedIn = element.Element("supported-in");
            if (supportedIn == null)
            {
                supportedIn = new XElement("supported-in");
                element.Add(supportedIn);
            }

            supportedIn.Add(new XElement("release", new XAttribute("name", releaseName), new XAttribute("framework", frameworkName)));
        }
    }
}
