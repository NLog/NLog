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

namespace MakeNLogXSD
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Xml;
    using System.Xml.Linq;

    public class XsdFileGenerator
    {
        private const string LayoutTypeName = "Layout";
        private const string WrapperTargetBaseName = "WrapperTargetBase";
        private const string FilteringWrapperBaseName = "FilteringWrapperBase";
        private const string XsString = "xs:string";
        private const string MinOccurs = "minOccurs";
        private const string MaxOccurs = "maxOccurs";
        private const string EnumTypeAttribute = "enumType";

        private static readonly string[] commaSeparatedTypePrefixes =
        [
            "System.Collections.Generic.ISet",
            "System.Collections.Generic.HashSet",
            "System.Collections.Generic.IList",
            "System.Collections.Generic.List",
            "System.Collections.Generic.IEnumerable",
            "System.Diagnostics.ActivitySpanId",
            "System.Diagnostics.ActivityTraceId",
        ];

        private static readonly XNamespace xsd = "http://www.w3.org/2001/XMLSchema";

        private readonly HashSet<string> typesEmitted;
        private readonly XElement template;
        private readonly XElement typesGoHere;
        private readonly XElement filtersGoHere;

        public XsdFileGenerator()
        {
            template = LoadTemplateXSD();

            filtersGoHere = template.Descendants("filters-go-here").Single();
            typesGoHere = template.Descendants("types-go-here").Single();

            typesEmitted = [LayoutTypeName]; // Already defined in the template, even when used as a collection item.
        }

        public string TargetNamespace { get; set; }

        public void ProcessApiFile(string apiFile)
        {
            Console.WriteLine("Processing API file '{0}'", Path.GetFullPath(apiFile));
            XElement api = XElement.Load(apiFile);

            foreach (var type in api.Elements("type"))
            {
                string typeName = (string)type.Attribute("name");

                string baseType = GetBaseType(type);

                if (baseType == null)
                {
                    continue;
                }

                var typeElement = new XElement(xsd + "complexType",
                    new XAttribute("name", (string)type.Attribute("name")),
                    new XElement(xsd + "complexContent",
                        new XElement(xsd + "extension",
                            new XAttribute("base", baseType),
                            GetPropertyGroup(type, baseType),
                            GetAttributeElements(type))));

                typesGoHere.AddBeforeSelf(typeElement);

                foreach (var enumProperty in type.Descendants("property").Where(c => (string)c.Attribute("type") == "Enum"))
                {
                    string enumType = (string)enumProperty.Attribute(EnumTypeAttribute);
                    if (typesEmitted.Add(enumType))
                    {
                        typesGoHere.AddBeforeSelf(GenerateEnumType(enumProperty));
                    }
                }

                foreach (var elementType in type.Descendants("elementType"))
                {
                    string collectionElementType = (string)elementType.Attribute("name");
                    if (typesEmitted.Add(collectionElementType))
                    {
                        typesGoHere.AddBeforeSelf(new XElement(xsd + "complexType",
                            new XAttribute("name", collectionElementType),
                            GetPropertyGroup(elementType),
                            GetAttributeElements(elementType)));
                    }
                }

                if (baseType == "Filter")
                {
                    filtersGoHere.AddBeforeSelf(new XElement(xsd + "element",
                        new XAttribute("name", typeName),
                        new XAttribute("type", typeName)));
                }
            }
        }

        private static string GetBaseType(XElement type)
        {
            switch ((string)type.Attribute("kind"))
            {
                case "target":
                    if ((string)type.Attribute("iscompound") == "1")
                    {
                        return "CompoundTargetBase";
                    }
                    if ((string)type.Attribute("iswrapper") == "1")
                    {
                        return (string)type.Attribute("name") == "FilteringWrapper" ? FilteringWrapperBaseName : WrapperTargetBaseName;
                    }
                    return "Target";

                case "filter":
                    return "Filter";

                case "layout":
                    return "StructuredLayout";

                case "time-source":
                    return "TimeSource";

                default:
                    return null;
            }
        }

        public void SaveResult(string outputFile)
        {
            template.Attribute("targetNamespace").Value = TargetNamespace;
            template.Attribute("xmlns").Value = TargetNamespace;
            filtersGoHere.Remove();
            typesGoHere.Remove();

            Console.WriteLine("Saving '{0}'", Path.GetFullPath(outputFile));
            template.Save(outputFile);
        }

        private XElement LoadTemplateXSD()
        {
            XElement xElement;

            using (var stream = GetType().Assembly.GetManifestResourceStream(GetType(), "TemplateXSD.xml"))
            {
                using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true });
                xElement = XElement.Load(reader);
            }

            return xElement;
        }

        private static List<XElement> GetAttributeElements(XElement type)
        {
            return type.Elements("property").Select(GetAttributeElement).Where(elem => elem != null).ToList();
        }

        /// <summary>
        /// Ignore if returns null
        /// </summary>
        private static XElement GetAttributeElement(XElement propertyElement)
        {
            var result = new XElement(xsd + "attribute",
                new XAttribute("name", (string)propertyElement.Attribute("camelName")));

            var propertyType = (string)propertyElement.Attribute("type");
            if (propertyType == "Collection")
            {
                return null;
            }

            if (propertyType == "Enum")
            {
                string enumType = (string)propertyElement.Attribute(EnumTypeAttribute);

                result.Add(new XAttribute("type", enumType));
            }
            else
            {
                string xsdType = GetXsdType(propertyType, true);
                if (xsdType == null)
                    return null;

                result.Add(new XAttribute("type", xsdType));
            }

            var summary = propertyElement.Element("doc")?.Element("summary");
            if (summary != null)
            {
                result.Add(new XElement(xsd + "annotation",
                    new XElement(xsd + "documentation",
                        GetSummaryDoc(summary))));
            }

            return result;
        }

        private static string GetSummaryDoc(XElement summary)
        {
            if (!summary.HasElements)
            {
                return summary.Value;
            }

            // Try to expand <see cref="..." />
            var summaryBuilder = new System.Text.StringBuilder();
            foreach (var item in summary.Nodes())
            {
                var element = item as XElement;
                if (element?.HasAttributes == true)
                {
                    if (element.IsEmpty)
                    {
                        summaryBuilder.Append(element.FirstAttribute.Value);
                    }
                    else
                    {
                        // Something else, abort the attempt to expand
                        return summary.Value;
                    }
                }
                else if (element != null)
                {
                    summaryBuilder.Append(element.Value);
                }
                else
                {
                    summaryBuilder.Append(item.ToString());
                }
            }

            return summaryBuilder.ToString();
        }

        private static XElement GenerateEnumType(XElement enumProperty)
        {
            var enumerationValues = enumProperty.Elements("enum")
                .Select(c => new XElement(xsd + "enumeration",
                                 new XAttribute("value", (string)c.Attribute("name"))));

            return new XElement(xsd + "simpleType",
                new XAttribute("name", (string)enumProperty.Attribute(EnumTypeAttribute)),
                new XElement(xsd + "restriction",
                    new XAttribute("base", XsString),
                    enumerationValues));
        }

        private XElement GetPropertyGroup(XElement type, string baseType = null)
        {
            var properties = GetPropertyElements(type);
            if (baseType != FilteringWrapperBaseName)
            {
                return new XElement(xsd + "choice",
                    new XAttribute(MinOccurs, "0"),
                    new XAttribute(MaxOccurs, "unbounded"),
                    properties);
            }

            // Reuse the wrapped target declarations as optional members of xs:all.
            // This accepts either order without allowing multiple filters.
            var wrapper = template.Elements(xsd + "complexType")
                .Single(t => (string)t.Attribute("name") == WrapperTargetBaseName);
            foreach (var target in wrapper.Descendants(xsd + "element"))
            {
                var optionalTarget = new XElement(target);
                optionalTarget.SetAttributeValue(MinOccurs, "0");
                properties.Add(optionalTarget);
            }

            return new XElement(xsd + "all", properties);
        }

        private static List<XElement> GetPropertyElements(XElement type)
        {
            var results = new List<XElement>();
            foreach (var propertyElement in type.Elements("property"))
            {
                var xElement = GetPropertyElement(propertyElement);
                if (xElement != null)
                {
                    results.Add(xElement);
                }
            }

            return results;
        }

        /// <summary>
        /// Ignore if returns null.
        /// </summary>
        private static XElement GetPropertyElement(XElement propertyElement)
        {
            var result = new XElement(xsd + "element",
                new XAttribute("name", (string)propertyElement.Attribute("camelName")));

            string propertyType = (string)propertyElement.Attribute("type");
            if (propertyType == "Collection")
            {
                result.Add(new XAttribute(MinOccurs, "0"));
                result.Add(new XAttribute(MaxOccurs, "unbounded"));
                var elementType = propertyElement.Element("elementType");
                result.Attribute("name").Value = (string)elementType.Attribute("elementTag");
                result.Add(new XAttribute("type", (string)elementType.Attribute("name")));
            }
            else if (propertyType == "Enum")
            {
                string enumType = (string)propertyElement.Attribute(EnumTypeAttribute);
                result.Add(new XAttribute("type", enumType));
                result.Add(new XAttribute(MinOccurs, "0"));
                result.Add(new XAttribute(MaxOccurs, "1"));
                string defaultValue = (string)propertyElement.Attribute("defaultValue");
                if (!string.IsNullOrEmpty(defaultValue))
                    result.Add(new XAttribute("default", defaultValue));
            }
            else
            {
                string xsdType = GetXsdType(propertyType, false);
                if (xsdType == null)
                    return null;

                result.Add(new XAttribute("type", xsdType));
                string defaultValue = (string)propertyElement.Attribute("defaultValue");
                string requiredValue = (string)propertyElement.Attribute("required");
                if (requiredValue == "1" && defaultValue == null && (xsdType.StartsWith("xs:") || xsdType == LayoutTypeName))
                    result.Add(new XAttribute(MinOccurs, "1"));
                else
                    result.Add(new XAttribute(MinOccurs, "0"));
                result.Add(new XAttribute(MaxOccurs, "1"));

                if (!string.IsNullOrEmpty(defaultValue) && xsdType.StartsWith("xs:"))
                    result.Add(new XAttribute("default", defaultValue));
            }

            return result;
        }

        private static readonly HashSet<string> IgnoreTypes = ["NLog.Targets.IFileCompressor"];

        private static string GetXsdType(string apiTypeName, bool attribute)
        {
            if (string.IsNullOrWhiteSpace(apiTypeName))
            {
                throw new NotSupportedException("Unknown API empty type '" + apiTypeName + "'.");
            }

            if (IgnoreTypes.Contains(apiTypeName))
            {
                return null;
            }

            switch (apiTypeName)
            {
                case LayoutTypeName:
                    return GetLayoutType(attribute);

                case "NLog.Filters.Filter":
                    return attribute ? null : "Filter";

                case "Condition":
                    return "Condition";

                case "LineEndingMode":
                    return "LineEndingMode";

                case "String":
                    return XsString;

                case "Integer":
                    return "xs:integer";

                case "Long":
                    return "xs:long";

                case "Byte":
                    return "xs:byte";

                case "Boolean":
                    return "xs:boolean";

                case "Encoding":
                    return XsString;

                case "Culture":
                    return XsString;

                case "Char":
                    return XsString;

                case "System.Type":
                    return XsString;

                case "System.Uri":
                    return "xs:anyURI";

                case "System.TimeSpan":
                    return XsString;

                default:
                    if (commaSeparatedTypePrefixes.Any(prefix => apiTypeName.StartsWith(prefix)))
                    {
                        //comma separated string
                        return XsString;
                    }

                    if (apiTypeName.StartsWith("NLog.Layouts.Layout`1"))
                    {
                        // Layout<T>
                        return GetLayoutType(attribute);
                    }

                    throw new NotSupportedException("Unknown API type '" + apiTypeName + "'.");
            }
        }

        private static string GetLayoutType(bool attribute)
        {
            return attribute ? "SimpleLayoutAttribute" : LayoutTypeName;
        }
    }
}
