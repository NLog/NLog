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
using System.Text;
using NLog.Targets;
using Xunit;

namespace NLog.UnitTests.Targets
{
    /// <summary>
    ///     Test via <see cref="IJsonConverter" /> path
    /// </summary>
    public class DefaultJsonSerializerClassTests : NLogTestBase
    {
        private static readonly object _testSyncObject = new object();

        private interface IExcludedInterface
        {
        }

        private sealed class ExcludedClass : IExcludedInterface
        {
            public string ExcludedString { get; set; }
            public override string ToString()
            {
                return "Skipped";
            }
        }

        private sealed class IncludedClass
        {
            public string IncludedString { get; set; }
        }

        private sealed class ContainerClass
        {
            public string S { get; set; }
            public ExcludedClass Excluded { get; set; }
            public IncludedClass Included { get; set; }
        }

        private sealed class ClassWithPublicField
        {
            public string Name { get; set; }
            public int Age;
        }

        private sealed class ClassWithOnlyFields
        {
            public string Name;
            public int Age;
        }

        private sealed class ClassWithNestedField
        {
            public IncludedClass Nested;
            public string Skipped = null;   // A null field must be left out of the JSON
        }

        private sealed class ClassWithMixedVisibility
        {
            public string Public;
            internal string Internal;
            private string _private = "hidden";
            public string ReadPrivate() => _private;
        }

        private class ClassWithBaseField
        {
            public string Name = "base";
        }

        private sealed class ClassWithShadowingField : ClassWithBaseField
        {
            public new string Name = "derived";
        }

        private static ContainerClass BuildSampleObject()
        {
            var testObject = new ContainerClass
            {
                S = "sample",
                Excluded = new ExcludedClass { ExcludedString = "shouldn't be serialized" },
                Included = new IncludedClass { IncludedString = "serialized" }
            };
            return testObject;
        }

        [Fact]
        public void SimpleValue_RegistersSerializeAsToString_ConvertsValue()
        {
            var logFactory = new LogFactory();
            logFactory.Setup().SetupSerialization(s => s.RegisterObjectTransformation<System.IO.MemoryStream>(o => o.Capacity));

            var testObject = new System.IO.MemoryStream(42);

            var sb = new StringBuilder();
            var options = new JsonSerializeOptions();
            var jsonSerializer = new DefaultJsonSerializer(logFactory.ServiceRepository);
            jsonSerializer.SerializeObject(testObject, sb, options);

            Assert.Equal($"{testObject.Capacity}", sb.ToString());
        }

        [Fact]
        public void IExcludedInterfaceSerializer_RegistersSerializeAsToString_InvokesToString()
        {
            var testObject = BuildSampleObject();

            var sb = new StringBuilder();
            var options = new JsonSerializeOptions();

            var logFactory = new LogFactory();
            logFactory.Setup().SetupSerialization(s => s.RegisterObjectTransformation<IExcludedInterface>(o => o.ToString()));

            var jsonSerializer = new DefaultJsonSerializer(logFactory.ServiceRepository);
            jsonSerializer.SerializeObject(testObject, sb, options);
            const string expectedValue =
                @"{""S"":""sample"",""Excluded"":""Skipped"",""Included"":{""IncludedString"":""serialized""}}";
            Assert.Equal(expectedValue, sb.ToString());
        }

        [Fact]
        public void ExcludedClassSerializer_RegistersSerializeAsToString_InvokesToString()
        {
            var testObject = BuildSampleObject();

            var sb = new StringBuilder();
            var options = new JsonSerializeOptions();

            var logFactory = new LogFactory();
            logFactory.Setup().SetupSerialization(s => s.RegisterObjectTransformation(typeof(ExcludedClass), o => o.ToString()));

            var jsonSerializer = new DefaultJsonSerializer(logFactory.ServiceRepository);
            jsonSerializer.SerializeObject(testObject, sb, options);
            const string expectedValue =
                @"{""S"":""sample"",""Excluded"":""Skipped"",""Included"":{""IncludedString"":""serialized""}}";
            Assert.Equal(expectedValue, sb.ToString());
        }

        [Fact]
        public void IncludePublicFields_TypeWithProperties_KeepsSerializingOnlyProperties()
        {
            var testObject = new ClassWithPublicField { Name = "John", Age = 42 };

            var sb = new StringBuilder();
            var options = new JsonSerializeOptions { IncludePublicFields = true };

            var jsonSerializer = new DefaultJsonSerializer(null);
            jsonSerializer.SerializeObject(testObject, sb, options);

            // Properties are what a type exposes, so a type that has them is unaffected
            Assert.Equal(@"{""Name"":""John""}", sb.ToString());
        }

        [Fact]
        public void IncludePublicFields_Disabled_SkipsPublicFields()
        {
            var testObject = new ClassWithPublicField { Name = "John", Age = 42 };

            var sb = new StringBuilder();
            var options = new JsonSerializeOptions { IncludePublicFields = false };

            var jsonSerializer = new DefaultJsonSerializer(null);
            jsonSerializer.SerializeObject(testObject, sb, options);

            Assert.Equal(@"{""Name"":""John""}", sb.ToString());
        }

        [Fact]
        public void IncludePublicFields_ClassWithoutProperties_SerializesFields()
        {
            var json = SerializeWithFields(new ClassWithOnlyFields { Name = "John", Age = 42 });
            Assert.Equal(@"{""Name"":""John"",""Age"":42}", json);
        }

        [Fact]
        public void IncludePublicFields_NullFieldValue_IsSkipped()
        {
            var json = SerializeWithFields(new ClassWithNestedField { Nested = new IncludedClass { IncludedString = "abc" } });
            Assert.Equal(@"{""Nested"":{""IncludedString"":""abc""}}", json);
        }

        [Fact]
        public void IncludePublicFields_NonPublicFields_AreNotSerialized()
        {
            var testObject = new ClassWithMixedVisibility { Public = "yes", Internal = "no" };
            Assert.Equal("hidden", testObject.ReadPrivate());
            Assert.Equal(@"{""Public"":""yes""}", SerializeWithFields(testObject));
        }

        [Fact]
        public void IncludePublicFields_WithoutSuppressSpaces_SeparatesWithSpace()
        {
            var sb = new StringBuilder();
            var options = new JsonSerializeOptions { IncludePublicFields = true, SuppressSpaces = false };
            new DefaultJsonSerializer(null).SerializeObject(new ClassWithOnlyFields { Name = "John", Age = 42 }, sb, options);
            Assert.Equal(@"{""Name"":""John"", ""Age"":42}", sb.ToString());
        }

        [Fact]
        public void IncludePublicFields_SameTypeWithAndWithoutOption_DoesNotShareCachedMembers()
        {
            var testObject = new ClassWithOnlyFields { Name = "John", Age = 42 };
            var jsonSerializer = new DefaultJsonSerializer(null);

            var withFields = new StringBuilder();
            jsonSerializer.SerializeObject(testObject, withFields, new JsonSerializeOptions { IncludePublicFields = true });
            var withoutFields = new StringBuilder();
            jsonSerializer.SerializeObject(testObject, withoutFields, new JsonSerializeOptions { IncludePublicFields = false });
            var withFieldsAgain = new StringBuilder();
            jsonSerializer.SerializeObject(testObject, withFieldsAgain, new JsonSerializeOptions { IncludePublicFields = true });

            Assert.Equal(@"{""Name"":""John"",""Age"":42}", withFields.ToString());
            Assert.DoesNotContain(@"""Age"":42", withoutFields.ToString());
            Assert.Equal(@"{""Name"":""John"",""Age"":42}", withFieldsAgain.ToString());
        }

        [Fact]
        public void IncludePublicFields_SameTypeWithoutOptionFirst_StillSerializesFieldsLater()
        {
            var testObject = new ClassWithOnlyFields { Name = "John", Age = 42 };
            var jsonSerializer = new DefaultJsonSerializer(null);

            var withoutFields = new StringBuilder();
            jsonSerializer.SerializeObject(testObject, withoutFields, new JsonSerializeOptions { IncludePublicFields = false });
            var withFields = new StringBuilder();
            jsonSerializer.SerializeObject(testObject, withFields, new JsonSerializeOptions { IncludePublicFields = true });
            var withoutFieldsAgain = new StringBuilder();
            jsonSerializer.SerializeObject(testObject, withoutFieldsAgain, new JsonSerializeOptions { IncludePublicFields = false });

            Assert.DoesNotContain(@"""Age"":42", withoutFields.ToString());
            Assert.Equal(@"{""Name"":""John"",""Age"":42}", withFields.ToString());
            Assert.Equal(withoutFields.ToString(), withoutFieldsAgain.ToString());
        }

        [Fact]
        public void IncludePublicFields_ShadowedField_IsWrittenOnce()
        {
            Assert.Equal(@"{""Name"":""derived""}", SerializeWithFields(new ClassWithShadowingField()));
        }

        [Fact]
        public void IncludePublicFields_ExpandoObject_StillEnumeratesEntries()
        {
            var testObject = new System.Collections.Generic.Dictionary<string, object> { { "Name", "John" }, { "Age", 42 } };
            Assert.Equal(@"{""Name"":""John"",""Age"":42}", SerializeWithFields(testObject));
        }

        [Fact]
        public void IncludePublicFields_Exception_KeepsArtificialTypeProperty()
        {
            var json = SerializeWithFields(new System.InvalidOperationException("Oops"));
            Assert.Contains(@"""Type"":""System.InvalidOperationException""", json);
            Assert.Contains(@"""Message"":""Oops""", json);
        }

        [Fact]
        public void IncludePublicFields_TypeWithoutFields_IsStableAcrossCalls()
        {
            var testObject = new IncludedClass { IncludedString = "abc" };
            Assert.Equal(@"{""IncludedString"":""abc""}", SerializeWithFields(testObject));
            Assert.Equal(@"{""IncludedString"":""abc""}", SerializeWithFields(testObject));
        }

        private class BaseWithProperty
        {
            public string Shadowed { get; set; }
        }

        private sealed class DerivedWithField : BaseWithProperty
        {
            public new string Shadowed;
        }

        private sealed class ExceptionWithTypeField : System.Exception
        {
            public string Type = "collides";
        }
        [Fact]
        public void IncludePublicFields_FieldShadowingInheritedProperty_EmitsMemberOnce()
        {
            var testObject = new DerivedWithField { Shadowed = "field" };
            ((BaseWithProperty)testObject).Shadowed = "property";

            Assert.Equal(@"{""Shadowed"":""property""}", SerializeWithFields(testObject));
        }

        [Fact]
        public void IncludePublicFields_ExceptionWithTypeField_KeepsArtificialTypeOnly()
        {
            var json = SerializeWithFields(new ExceptionWithTypeField());

            Assert.Contains(@"""Type"":""" + typeof(ExceptionWithTypeField).ToString() + @"""", json);
            Assert.DoesNotContain(@"""Type"":""collides""", json);
        }


        private static string SerializeWithFields(object value)
        {
            var sb = new StringBuilder();
            var options = new JsonSerializeOptions { IncludePublicFields = true, SuppressSpaces = true };
            new DefaultJsonSerializer(null).SerializeObject(value, sb, options);
            return sb.ToString();
        }

        private enum SampleStatus
        {
            Pending = 1,
            Active = 2,
        }

        private struct SampleValueStruct
        {
            public int Code { get; set; }
            public double Score { get; set; }
            public bool Enabled { get; set; }
        }

        private sealed class AllValueTypesDto
        {
            public bool FlagTrue { get; set; }
            public bool FlagFalse { get; set; }
            public char PlainChar { get; set; }
            public char QuoteChar { get; set; }
            public char ControlChar { get; set; }
            public char UnicodeChar { get; set; }
            public byte ByteVal { get; set; }
            public sbyte SByteVal { get; set; }
            public short Int16Val { get; set; }
            public ushort UInt16Val { get; set; }
            public int Int32Val { get; set; }
            public uint UInt32Val { get; set; }
            public long Int64Val { get; set; }
            public ulong UInt64Val { get; set; }
            public float FloatWhole { get; set; }
            public float FloatFrac { get; set; }
            public float FloatNaN { get; set; }
            public float FloatInf { get; set; }
            public double DoubleWhole { get; set; }
            public double DoubleNegWhole { get; set; }
            public double DoubleFrac { get; set; }
            public double DoubleSci { get; set; }
            public double DoubleNegInf { get; set; }
            public decimal DecimalWhole { get; set; }
            public decimal DecimalScaledZero { get; set; }
            public decimal DecimalLargeWhole { get; set; }
            public decimal DecimalFrac { get; set; }
            public DateTime CreatedUtc { get; set; }
            public DateTime CreatedWholeUnspecified { get; set; }
            public DateTimeOffset UpdatedAt { get; set; }
            public TimeSpan Duration { get; set; }
            public Guid CorrelationId { get; set; }
            public SampleStatus Status { get; set; }
            public bool? NullableBoolWithValue { get; set; }
            public bool? NullableBoolNull { get; set; }
            public char? NullableCharWithValue { get; set; }
            public char? NullableCharNull { get; set; }
            public byte? NullableByteWithValue { get; set; }
            public byte? NullableByteNull { get; set; }
            public sbyte? NullableSByteWithValue { get; set; }
            public sbyte? NullableSByteNull { get; set; }
            public short? NullableInt16WithValue { get; set; }
            public short? NullableInt16Null { get; set; }
            public ushort? NullableUInt16WithValue { get; set; }
            public ushort? NullableUInt16Null { get; set; }
            public int? NullableIntWithValue { get; set; }
            public int? NullableIntNull { get; set; }
            public uint? NullableUIntWithValue { get; set; }
            public uint? NullableUIntNull { get; set; }
            public long? NullableInt64WithValue { get; set; }
            public long? NullableInt64Null { get; set; }
            public ulong? NullableUInt64WithValue { get; set; }
            public ulong? NullableUInt64Null { get; set; }
            public float? NullableFloatWithValue { get; set; }
            public float? NullableFloatNull { get; set; }
            public double? NullableDoubleWithValue { get; set; }
            public double? NullableDoubleNull { get; set; }
            public decimal? NullableDecimalWithValue { get; set; }
            public decimal? NullableDecimalNull { get; set; }
            public DateTime? NullableDateTimeWithValue { get; set; }
            public DateTime? NullableDateTimeNull { get; set; }
            public DateTimeOffset? NullableDateTimeOffsetWithValue { get; set; }
            public DateTimeOffset? NullableDateTimeOffsetNull { get; set; }
            public TimeSpan? NullableTimeSpanWithValue { get; set; }
            public TimeSpan? NullableTimeSpanNull { get; set; }
            public Guid? NullableGuidWithValue { get; set; }
            public Guid? NullableGuidNull { get; set; }
            public SampleStatus? NullableStatusWithValue { get; set; }
            public SampleStatus? NullableStatusNull { get; set; }
            public string Label { get; set; }
            public string NullLabel { get; set; }
            public IncludedClass Nested { get; set; }
            public AllValueTypesDto Self { get; set; }
        }

        private sealed class ThrowingFormattable : System.IFormattable
        {
            public string ToString(string format, System.IFormatProvider formatProvider) => throw new System.InvalidOperationException("format boom");
        }

        private sealed class ThrowingValueTypesDto
        {
            public int ThrowingFirst => throw new System.InvalidOperationException("boom");
            public int Before { get; set; }
            public int ThrowingInt => throw new System.InvalidOperationException("boom");
            public DateTime? ThrowingDate => throw new System.InvalidOperationException("boom");
            public ThrowingFormattable BadFormattable { get; set; } = new ThrowingFormattable();
            public double After { get; set; }
        }

        private sealed class UnboxedAllocationSample
        {
            public System.DateTime Created { get; set; }
            public bool Valid { get; set; }
            public char Grade { get; set; }
            public byte Retries { get; set; }
            public short Delta { get; set; }
            public ushort Port { get; set; }
            public int Count { get; set; }
            public uint Flags { get; set; }
            public long Total { get; set; }
            public ulong Mask { get; set; }
            public float Ratio { get; set; }
            public double Amount { get; set; }
            public decimal Price { get; set; }
            public System.DateTimeOffset Timestamp { get; set; }
            public System.TimeSpan Elapsed { get; set; }
            public System.Guid RequestId { get; set; }
            public int? OptionalCount { get; set; }
            public int? MissingCount { get; set; }
        }

        private static AllValueTypesDto CreateAllValueTypesSample()
        {
            var dto = new AllValueTypesDto
            {
                FlagTrue = true,
                FlagFalse = false,
                PlainChar = 'Z',
                QuoteChar = '"',
                ControlChar = (char)0x1f,
                UnicodeChar = '\u00a9',
                ByteVal = 250,
                SByteVal = -120,
                Int16Val = -32000,
                UInt16Val = 65000,
                Int32Val = -123456789,
                UInt32Val = 4000000000U,
                Int64Val = -9000000000000L,
                UInt64Val = 18000000000000000000UL,
                FloatWhole = 1f,
                FloatFrac = 1.5f,
                FloatNaN = float.NaN,
                FloatInf = float.PositiveInfinity,
                DoubleWhole = 0d,
                DoubleNegWhole = -5d,
                DoubleFrac = 3.14159265d,
                DoubleSci = 5e30d,
                DoubleNegInf = double.NegativeInfinity,
                DecimalWhole = 42m,
                DecimalScaledZero = 1.00m,
                DecimalLargeWhole = 5000000000m,
                DecimalFrac = 19.95m,
                CreatedUtc = new System.DateTime(2026, 11, 18, 17, 51, 39, 123, System.DateTimeKind.Utc),
                CreatedWholeUnspecified = new System.DateTime(2026, 11, 18, 17, 51, 39, System.DateTimeKind.Unspecified),
                UpdatedAt = new System.DateTimeOffset(2026, 11, 18, 19, 51, 39, System.TimeSpan.FromHours(2)),
                Duration = new System.TimeSpan(1, 2, 3, 4, 500),
                CorrelationId = new System.Guid("01234567-89ab-cdef-0123-456789abcdef"),
                Status = SampleStatus.Active,
                NullableBoolWithValue = false,
                NullableBoolNull = null,
                NullableCharWithValue = 'Q',
                NullableCharNull = null,
                NullableByteWithValue = 12,
                NullableByteNull = null,
                NullableSByteWithValue = -12,
                NullableSByteNull = null,
                NullableInt16WithValue = -1234,
                NullableInt16Null = null,
                NullableUInt16WithValue = 1234,
                NullableUInt16Null = null,
                NullableIntWithValue = 77,
                NullableIntNull = null,
                NullableUIntWithValue = 88U,
                NullableUIntNull = null,
                NullableInt64WithValue = -9999999999L,
                NullableInt64Null = null,
                NullableUInt64WithValue = 9999999999UL,
                NullableUInt64Null = null,
                NullableFloatWithValue = 2.25f,
                NullableFloatNull = null,
                NullableDoubleWithValue = 6.5d,
                NullableDoubleNull = null,
                NullableDecimalWithValue = 12.34m,
                NullableDecimalNull = null,
                NullableDateTimeWithValue = new System.DateTime(2026, 12, 1, 8, 30, 0, System.DateTimeKind.Utc),
                NullableDateTimeNull = null,
                NullableDateTimeOffsetWithValue = new System.DateTimeOffset(2026, 12, 1, 10, 30, 0, System.TimeSpan.FromHours(-5)),
                NullableDateTimeOffsetNull = null,
                NullableTimeSpanWithValue = System.TimeSpan.FromMinutes(90),
                NullableTimeSpanNull = null,
                NullableGuidWithValue = new System.Guid("fedcba98-7654-3210-fedc-ba9876543210"),
                NullableGuidNull = null,
                NullableStatusWithValue = SampleStatus.Pending,
                NullableStatusNull = null,
                Label = "hello \"world\"",
                NullLabel = null,
                Nested = new IncludedClass { IncludedString = "inner" },
            };
            dto.Self = dto;
            return dto;
        }

        [Theory]
        [InlineData(true, false, false)]
        [InlineData(false, false, false)]
        [InlineData(true, true, false)]
        [InlineData(true, false, true)]
        public void FastPropertyVisitor_AllValueTypes_MatchesInitialReflectionOutput(bool suppressSpaces, bool escapeUnicode, bool enumAsInteger)
        {
            var sample = CreateAllValueTypesSample();
            var options = new JsonSerializeOptions
            {
                SuppressSpaces = suppressSpaces,
                EscapeUnicode = escapeUnicode,
                EnumAsInteger = enumAsInteger,
            };

            var culture = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");

                // First call on a fresh serializer uses PropertyInfo reflection; second call uses FastPropertyLookup + PropertyValueExtractor
                var jsonSerializer = new DefaultJsonSerializer(null);
                var firstPass = new StringBuilder();
                jsonSerializer.SerializeObject(sample, firstPass, options);

                var secondPass = new StringBuilder();
                jsonSerializer.SerializeObject(sample, secondPass, options);

                var secondJson = secondPass.ToString();
                var sep = suppressSpaces ? "," : ", ";
                var expectedUnicodeChar = escapeUnicode ? "\\u00a9" : "\u00a9";
                var expectedStatus = enumAsInteger ? "2" : "\"Active\"";
                var expectedNullableStatus = enumAsInteger ? "1" : "\"Pending\"";
                var expectedJson = "{" + string.Join(sep, new[]
                {
                    "\"FlagTrue\":true",
                    "\"FlagFalse\":false",
                    "\"PlainChar\":\"Z\"",
                    "\"QuoteChar\":\"\\\"\"",
                    "\"ControlChar\":\"\\u001f\"",
                    $"\"UnicodeChar\":\"{expectedUnicodeChar}\"",
                    "\"ByteVal\":250",
                    "\"SByteVal\":-120",
                    "\"Int16Val\":-32000",
                    "\"UInt16Val\":65000",
                    "\"Int32Val\":-123456789",
                    "\"UInt32Val\":4000000000",
                    "\"Int64Val\":-9000000000000",
                    "\"UInt64Val\":18000000000000000000",
                    "\"FloatWhole\":1.0",
                    "\"FloatFrac\":1.5",
                    "\"FloatNaN\":\"NaN\"",
                    "\"FloatInf\":\"Infinity\"",
                    "\"DoubleWhole\":0.0",
                    "\"DoubleNegWhole\":-5.0",
                    "\"DoubleFrac\":3.14159265",
                    "\"DoubleSci\":5E+30",
                    "\"DoubleNegInf\":\"-Infinity\"",
                    "\"DecimalWhole\":42.0",
#if NETFRAMEWORK
                    "\"DecimalScaledZero\":1.0",
#else
                    "\"DecimalScaledZero\":1.00",
#endif
                    "\"DecimalLargeWhole\":5000000000.0",
                    "\"DecimalFrac\":19.95",
                    "\"CreatedUtc\":\"2026-11-18T17:51:39.123Z\"",
                    "\"CreatedWholeUnspecified\":\"2026-11-18T17:51:39Z\"",
                    "\"UpdatedAt\":\"2026-11-18 19:51:39 +02:00\"",
                    "\"Duration\":\"1.02:03:04.5000000\"",
                    "\"CorrelationId\":\"01234567-89ab-cdef-0123-456789abcdef\"",
                    $"\"Status\":{expectedStatus}",
                    "\"NullableBoolWithValue\":false",
                    "\"NullableCharWithValue\":\"Q\"",
                    "\"NullableByteWithValue\":12",
                    "\"NullableSByteWithValue\":-12",
                    "\"NullableInt16WithValue\":-1234",
                    "\"NullableUInt16WithValue\":1234",
                    "\"NullableIntWithValue\":77",
                    "\"NullableUIntWithValue\":88",
                    "\"NullableInt64WithValue\":-9999999999",
                    "\"NullableUInt64WithValue\":9999999999",
                    "\"NullableFloatWithValue\":2.25",
                    "\"NullableDoubleWithValue\":6.5",
                    "\"NullableDecimalWithValue\":12.34",
                    "\"NullableDateTimeWithValue\":\"2026-12-01T08:30:00Z\"",
                    "\"NullableDateTimeOffsetWithValue\":\"2026-12-01 10:30:00 -05:00\"",
                    "\"NullableTimeSpanWithValue\":\"01:30:00\"",
                    "\"NullableGuidWithValue\":\"fedcba98-7654-3210-fedc-ba9876543210\"",
                    $"\"NullableStatusWithValue\":{expectedNullableStatus}",
                    "\"Label\":\"hello \\\"world\\\"\"",
                    "\"Nested\":{\"IncludedString\":\"inner\"}",
                }) + "}";

                Assert.Equal(expectedJson, firstPass.ToString());
                Assert.Equal(expectedJson, secondJson);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = culture;
            }
        }

        [Fact]
        public void FastPropertyVisitor_ThrowingValueTypeGetters_SkipsOnlyThrowingProperties()
        {
            var sample = new ThrowingValueTypesDto { Before = 10, After = 2.5 };
            var jsonSerializer = new DefaultJsonSerializer(null);
            var options = new JsonSerializeOptions();

            var firstPass = new StringBuilder();
            jsonSerializer.SerializeObject(sample, firstPass, options);

            var secondPass = new StringBuilder();
            jsonSerializer.SerializeObject(sample, secondPass, options);

            Assert.Equal(@"{""Before"":10,""After"":2.5}", firstPass.ToString());
            Assert.Equal(@"{""Before"":10,""After"":2.5}", secondPass.ToString());
        }

        [Fact]
        public void FastPropertyVisitor_StructWithProperties_SerializesConsistentlyAcrossCalls()
        {
            var sample = new SampleValueStruct { Code = 200, Score = 99.0, Enabled = true };
            var jsonSerializer = new DefaultJsonSerializer(null);
            var options = new JsonSerializeOptions();

            var firstPass = new StringBuilder();
            jsonSerializer.SerializeObject(sample, firstPass, options);

            var secondPass = new StringBuilder();
            jsonSerializer.SerializeObject(sample, secondPass, options);

            Assert.Equal(@"{""Code"":200,""Score"":99.0,""Enabled"":true}", firstPass.ToString());
            Assert.Equal(firstPass.ToString(), secondPass.ToString());
        }

        [Fact]
        public void ObjectReflectionCache_FastPropertyExtractor_PreservesBoxedRuntimeTypesForObjectPath()
        {
            var cache = new NLog.Internal.ObjectReflectionCache(LogManager.LogFactory.ServiceRepository);
            var sample = CreateAllValueTypesSample();

            // Populate FastLookup
            _ = cache.LookupObjectProperties(sample);
            _ = cache.LookupObjectProperties(sample);

            Assert.True(cache.TryGetObjectProperty(sample, new[] { nameof(AllValueTypesDto.ByteVal) }, out var byteObj));
            Assert.IsType<byte>(byteObj);
            Assert.Equal((byte)250, byteObj);

            Assert.True(cache.TryGetObjectProperty(sample, new[] { nameof(AllValueTypesDto.Int16Val) }, out var shortObj));
            Assert.IsType<short>(shortObj);
            Assert.Equal((short)-32000, shortObj);

            Assert.True(cache.TryGetObjectProperty(sample, new[] { nameof(AllValueTypesDto.FlagTrue) }, out var boolObj));
            Assert.IsType<bool>(boolObj);
            Assert.True((bool)boolObj);
        }

#if NET
        private sealed class ReferenceOnlySample
        {
            public string Label { get; set; }
        }

        [Fact]
        public void FastPropertyVisitor_CommonValueTypeProperties_DoesNotBoxProperties()
        {
            var baselineSample = new ReferenceOnlySample { Label = "ok" };
            var sample = new UnboxedAllocationSample
            {
                Created = new System.DateTime(2026, 11, 18, 17, 51, 39, System.DateTimeKind.Utc),
                Valid = true,
                Grade = 'A',
                Retries = 3,
                Delta = -12,
                Port = 8080,
                Count = 42,
                Flags = 7U,
                Total = 9876543210L,
                Mask = 12345678901234UL,
                Ratio = 1.25f,
                Amount = 1.4d,
                Price = 19.99m,
                Timestamp = new System.DateTimeOffset(2026, 11, 18, 17, 51, 39, System.TimeSpan.Zero),
                Elapsed = System.TimeSpan.FromMilliseconds(1250),
                RequestId = new System.Guid("01234567-89ab-cdef-0123-456789abcdef"),
                OptionalCount = 9,
                MissingCount = null,
            };

            var jsonSerializer = new DefaultJsonSerializer(null);
            var options = new JsonSerializeOptions();
            var sb = new StringBuilder(512);

            // Warm up reflection cache, FastPropertyLookup delegates, and JIT for both types
            for (int i = 0; i < 3; ++i)
            {
                sb.Clear();
                jsonSerializer.SerializeObject(baselineSample, sb, options);
                sb.Clear();
                jsonSerializer.SerializeObject(sample, sb, options);
            }

            long baselineAllocated = long.MaxValue;
            long sampleAllocated = long.MaxValue;
            for (int i = 0; i < 3; ++i)
            {
                sb.Clear();
                long beforeBaseline = System.GC.GetAllocatedBytesForCurrentThread();
                jsonSerializer.SerializeObject(baselineSample, sb, options);
                baselineAllocated = System.Math.Min(baselineAllocated, System.GC.GetAllocatedBytesForCurrentThread() - beforeBaseline);

                sb.Clear();
                long beforeSample = System.GC.GetAllocatedBytesForCurrentThread();
                jsonSerializer.SerializeObject(sample, sb, options);
                sampleAllocated = System.Math.Min(sampleAllocated, System.GC.GetAllocatedBytesForCurrentThread() - beforeSample);
            }

            Assert.True(sampleAllocated <= baselineAllocated, $"Expected zero boxing allocations beyond baseline ({baselineAllocated} bytes), but allocated {sampleAllocated} bytes.");
            Assert.Contains(@"""Amount"":1.4", sb.ToString());
            Assert.Contains(@"""Price"":19.99", sb.ToString());
            Assert.DoesNotContain("MissingCount", sb.ToString());
        }
#endif
    }
}
