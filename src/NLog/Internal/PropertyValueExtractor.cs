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

namespace NLog.Internal
{
    using System;
    using System.Reflection;

    internal interface IObjectPropertyVisitor
    {
        void VisitBoolean(string name, bool value);
        void VisitChar(string name, char value);
        void VisitInt32(string name, int value);
        void VisitUInt32(string name, uint value);
        void VisitInt64(string name, long value);
        void VisitUInt64(string name, ulong value);
        void VisitSingle(string name, float value);
        void VisitDouble(string name, double value);
        void VisitDecimal(string name, decimal value);
        void VisitDateTime(string name, DateTime value);
        void VisitDateTimeOffset(string name, DateTimeOffset value);
#if !NET35
        void VisitTimeSpan(string name, TimeSpan value);
#endif
        void VisitGuid(string name, Guid value);
        void VisitObject(string name, object? value, TypeCode typeCode);
    }

    internal abstract class PropertyValueExtractor
    {
        protected readonly string Name;

        protected PropertyValueExtractor(string name)
        {
            Name = name;
        }

        public abstract object? GetBoxedValue(object owner);

        public abstract void Accept<TVisitor>(object owner, ref TVisitor visitor)
            where TVisitor : struct, IObjectPropertyVisitor;

        public static PropertyValueExtractor? TryCreate(string name, Type propertyType, MethodInfo getterMethod)
        {
            var underlyingType = Nullable.GetUnderlyingType(propertyType);
            var targetType = underlyingType ?? propertyType;
            if (targetType.IsEnum)
            {
                return null;
            }

            bool isNullable = underlyingType != null;
            switch (Type.GetTypeCode(targetType))
            {
                case TypeCode.Boolean:
                    return TryCreateExtractor<bool>(name, getterMethod, isNullable, static (n, g, ng) => new BooleanExtractor(n, g, ng));
                case TypeCode.Char:
                    return TryCreateExtractor<char>(name, getterMethod, isNullable, static (n, g, ng) => new CharExtractor(n, g, ng));
                case TypeCode.Byte:
                    return TryCreateExtractor<byte>(name, getterMethod, isNullable, static (n, g, ng) => new ByteExtractor(n, g, ng));
                case TypeCode.SByte:
                    return TryCreateExtractor<sbyte>(name, getterMethod, isNullable, static (n, g, ng) => new SByteExtractor(n, g, ng));
                case TypeCode.Int16:
                    return TryCreateExtractor<short>(name, getterMethod, isNullable, static (n, g, ng) => new Int16Extractor(n, g, ng));
                case TypeCode.UInt16:
                    return TryCreateExtractor<ushort>(name, getterMethod, isNullable, static (n, g, ng) => new UInt16Extractor(n, g, ng));
                case TypeCode.Int32:
                    return TryCreateExtractor<int>(name, getterMethod, isNullable, static (n, g, ng) => new Int32Extractor(n, g, ng));
                case TypeCode.UInt32:
                    return TryCreateExtractor<uint>(name, getterMethod, isNullable, static (n, g, ng) => new UInt32Extractor(n, g, ng));
                case TypeCode.Int64:
                    return TryCreateExtractor<long>(name, getterMethod, isNullable, static (n, g, ng) => new Int64Extractor(n, g, ng));
                case TypeCode.UInt64:
                    return TryCreateExtractor<ulong>(name, getterMethod, isNullable, static (n, g, ng) => new UInt64Extractor(n, g, ng));
                case TypeCode.Single:
                    return TryCreateExtractor<float>(name, getterMethod, isNullable, static (n, g, ng) => new SingleExtractor(n, g, ng));
                case TypeCode.Double:
                    return TryCreateExtractor<double>(name, getterMethod, isNullable, static (n, g, ng) => new DoubleExtractor(n, g, ng));
                case TypeCode.Decimal:
                    return TryCreateExtractor<decimal>(name, getterMethod, isNullable, static (n, g, ng) => new DecimalExtractor(n, g, ng));
                case TypeCode.DateTime:
                    return TryCreateExtractor<DateTime>(name, getterMethod, isNullable, static (n, g, ng) => new DateTimeExtractor(n, g, ng));
                case TypeCode.Object:
                    if (targetType == typeof(DateTimeOffset))
                        return TryCreateExtractor<DateTimeOffset>(name, getterMethod, isNullable, static (n, g, ng) => new DateTimeOffsetExtractor(n, g, ng));
                    if (targetType == typeof(Guid))
                        return TryCreateExtractor<Guid>(name, getterMethod, isNullable, static (n, g, ng) => new GuidExtractor(n, g, ng));
#if !NET35
                    if (targetType == typeof(TimeSpan))
                        return TryCreateExtractor<TimeSpan>(name, getterMethod, isNullable, static (n, g, ng) => new TimeSpanExtractor(n, g, ng));
#endif
                    return null;
                default:
                    return null;
            }
        }

        private static PropertyValueExtractor? TryCreateExtractor<TValue>(
            string name,
            MethodInfo getterMethod,
            bool isNullable,
            Func<string, Func<object, TValue>?, Func<object, TValue?>?, PropertyValueExtractor> factory)
            where TValue : struct
        {
            if (isNullable)
            {
                var getter = ReflectionHelpers.TryCreatePropertyGetter<TValue?>(getterMethod);
                return getter != null ? factory(name, null, getter) : null;
            }
            else
            {
                var getter = ReflectionHelpers.TryCreatePropertyGetter<TValue>(getterMethod);
                return getter != null ? factory(name, getter, null) : null;
            }
        }

        private abstract class TypedExtractor<TValue> : PropertyValueExtractor
            where TValue : struct
        {
            protected readonly Func<object, TValue>? Getter;
            protected readonly Func<object, TValue?>? NullableGetter;

            protected TypedExtractor(string name, Func<object, TValue>? getter, Func<object, TValue?>? nullableGetter)
                : base(name)
            {
                Getter = getter;
                NullableGetter = nullableGetter;
            }

            public override object? GetBoxedValue(object owner)
                => Getter != null ? (object)Getter(owner) : NullableGetter?.Invoke(owner);

            public override void Accept<TVisitor>(object owner, ref TVisitor visitor)
            {
                if (Getter != null)
                {
                    VisitValue(ref visitor, Getter(owner));
                }
                else if (NullableGetter != null)
                {
                    var value = NullableGetter(owner);
                    if (value.HasValue)
                        VisitValue(ref visitor, value.Value);
                }
            }

            protected abstract void VisitValue<TVisitor>(ref TVisitor visitor, TValue value)
                where TVisitor : struct, IObjectPropertyVisitor;
        }

        private sealed class BooleanExtractor : TypedExtractor<bool>
        {
            public BooleanExtractor(string name, Func<object, bool>? getter, Func<object, bool?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, bool value) => visitor.VisitBoolean(Name, value);
        }

        private sealed class CharExtractor : TypedExtractor<char>
        {
            public CharExtractor(string name, Func<object, char>? getter, Func<object, char?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, char value) => visitor.VisitChar(Name, value);
        }

        private sealed class ByteExtractor : TypedExtractor<byte>
        {
            public ByteExtractor(string name, Func<object, byte>? getter, Func<object, byte?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, byte value) => visitor.VisitInt32(Name, value);
        }

        private sealed class SByteExtractor : TypedExtractor<sbyte>
        {
            public SByteExtractor(string name, Func<object, sbyte>? getter, Func<object, sbyte?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, sbyte value) => visitor.VisitInt32(Name, value);
        }

        private sealed class Int16Extractor : TypedExtractor<short>
        {
            public Int16Extractor(string name, Func<object, short>? getter, Func<object, short?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, short value) => visitor.VisitInt32(Name, value);
        }

        private sealed class UInt16Extractor : TypedExtractor<ushort>
        {
            public UInt16Extractor(string name, Func<object, ushort>? getter, Func<object, ushort?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, ushort value) => visitor.VisitInt32(Name, value);
        }

        private sealed class Int32Extractor : TypedExtractor<int>
        {
            public Int32Extractor(string name, Func<object, int>? getter, Func<object, int?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, int value) => visitor.VisitInt32(Name, value);
        }

        private sealed class UInt32Extractor : TypedExtractor<uint>
        {
            public UInt32Extractor(string name, Func<object, uint>? getter, Func<object, uint?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, uint value) => visitor.VisitUInt32(Name, value);
        }

        private sealed class Int64Extractor : TypedExtractor<long>
        {
            public Int64Extractor(string name, Func<object, long>? getter, Func<object, long?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, long value) => visitor.VisitInt64(Name, value);
        }

        private sealed class UInt64Extractor : TypedExtractor<ulong>
        {
            public UInt64Extractor(string name, Func<object, ulong>? getter, Func<object, ulong?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, ulong value) => visitor.VisitUInt64(Name, value);
        }

        private sealed class SingleExtractor : TypedExtractor<float>
        {
            public SingleExtractor(string name, Func<object, float>? getter, Func<object, float?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, float value) => visitor.VisitSingle(Name, value);
        }

        private sealed class DoubleExtractor : TypedExtractor<double>
        {
            public DoubleExtractor(string name, Func<object, double>? getter, Func<object, double?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, double value) => visitor.VisitDouble(Name, value);
        }

        private sealed class DecimalExtractor : TypedExtractor<decimal>
        {
            public DecimalExtractor(string name, Func<object, decimal>? getter, Func<object, decimal?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, decimal value) => visitor.VisitDecimal(Name, value);
        }

        private sealed class DateTimeExtractor : TypedExtractor<DateTime>
        {
            public DateTimeExtractor(string name, Func<object, DateTime>? getter, Func<object, DateTime?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, DateTime value) => visitor.VisitDateTime(Name, value);
        }

        private sealed class DateTimeOffsetExtractor : TypedExtractor<DateTimeOffset>
        {
            public DateTimeOffsetExtractor(string name, Func<object, DateTimeOffset>? getter, Func<object, DateTimeOffset?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, DateTimeOffset value) => visitor.VisitDateTimeOffset(Name, value);
        }

#if !NET35
        private sealed class TimeSpanExtractor : TypedExtractor<TimeSpan>
        {
            public TimeSpanExtractor(string name, Func<object, TimeSpan>? getter, Func<object, TimeSpan?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, TimeSpan value) => visitor.VisitTimeSpan(Name, value);
        }
#endif

        private sealed class GuidExtractor : TypedExtractor<Guid>
        {
            public GuidExtractor(string name, Func<object, Guid>? getter, Func<object, Guid?>? nullableGetter)
                : base(name, getter, nullableGetter)
            {
            }

            protected override void VisitValue<TVisitor>(ref TVisitor visitor, Guid value) => visitor.VisitGuid(Name, value);
        }
    }
}
