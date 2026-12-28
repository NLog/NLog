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

namespace NLog.Conditions
{
    using System;
    using System.Globalization;
    using NLog.Common;
    using NLog.Internal;

    /// <summary>
    /// Condition relational (<b>==</b>, <b>!=</b>, <b>&lt;</b>, <b>&lt;=</b>,
    /// <b>&gt;</b> or <b>&gt;=</b>) expression.
    /// </summary>
    internal sealed class ConditionRelationalExpression : ConditionExpression
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ConditionRelationalExpression" /> class.
        /// </summary>
        /// <param name="leftExpression">The left expression.</param>
        /// <param name="rightExpression">The right expression.</param>
        /// <param name="relationalOperator">The relational operator.</param>
        public ConditionRelationalExpression(ConditionExpression leftExpression, ConditionExpression rightExpression, ConditionRelationalOperator relationalOperator)
        {
            LeftExpression = leftExpression;
            RightExpression = rightExpression;
            RelationalOperator = relationalOperator;
        }

        /// <summary>
        /// Gets the left expression.
        /// </summary>
        /// <value>The left expression.</value>
        public ConditionExpression LeftExpression { get; }

        /// <summary>
        /// Gets the right expression.
        /// </summary>
        /// <value>The right expression.</value>
        public ConditionExpression RightExpression { get; }

        /// <summary>
        /// Gets the relational operator.
        /// </summary>
        /// <value>The operator.</value>
        public ConditionRelationalOperator RelationalOperator { get; }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"({LeftExpression} {GetOperatorString()} {RightExpression})";
        }

        /// <inheritdoc/>
        protected override object EvaluateNode(LogEventInfo context)
        {
            var v1 = LeftExpression.Evaluate(context);
            var v2 = RightExpression.Evaluate(context);

            return Compare(v1, v2, RelationalOperator) ? BoxedTrue : BoxedFalse;
        }

        /// <summary>
        /// Compares the specified values using specified relational operator.
        /// </summary>
        private static bool Compare(object? leftValue, object? rightValue, ConditionRelationalOperator relationalOperator)
        {
            var result = CompareValues(leftValue, rightValue);
            if (!result.HasValue)
            {
                // Incomparable types behave like double.NaN: only != is true
                return relationalOperator == ConditionRelationalOperator.NotEqual;
            }

            switch (relationalOperator)
            {
                case ConditionRelationalOperator.Equal:
                    return result == 0;

                case ConditionRelationalOperator.NotEqual:
                    return result != 0;

                case ConditionRelationalOperator.Greater:
                    return result > 0;

                case ConditionRelationalOperator.GreaterOrEqual:
                    return result >= 0;

                case ConditionRelationalOperator.LessOrEqual:
                    return result <= 0;

                case ConditionRelationalOperator.Less:
                    return result < 0;

                default:
                    throw new NotSupportedException($"Relational operator {relationalOperator} is not supported.");
            }
        }

        private static int? CompareValues(object? leftValue, object? rightValue)
        {
            if (ReferenceEquals(leftValue, rightValue))
                return 0;

            System.Collections.IComparer valueComparer = StringComparer.Ordinal;
            if (leftValue is null || rightValue is null || leftValue.GetType() == rightValue.GetType())
                return valueComparer.Compare(leftValue, rightValue);

            var leftTypeCode = Convert.GetTypeCode(leftValue);
            var rightTypeCode = Convert.GetTypeCode(rightValue);
            if (IsNumericKind(leftTypeCode, leftValue) && IsNumericKind(rightTypeCode, rightValue))
            {
                try
                {
                    if (IsFloatingPoint(leftTypeCode, rightTypeCode))
                        return Convert.ToDouble(leftValue, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(rightValue, CultureInfo.InvariantCulture));
                    else
                        return ConvertToDecimal(leftValue, leftTypeCode, rightTypeCode).CompareTo(ConvertToDecimal(rightValue, rightTypeCode, leftTypeCode));
                }
                catch (Exception ex)
                {
                    InternalLogger.Debug("numeric comparison of {0} and {1} failed - {2}", leftValue, rightValue, ex.Message);
                }
            }
            else
            {
                // Promote to the highest typecode value (except string).
                var promoteLeft = leftTypeCode == TypeCode.String ||
                                  (rightTypeCode > leftTypeCode && rightTypeCode != TypeCode.String);
                if (promoteLeft ? TryConvert(ref leftValue, rightValue.GetType()) : TryConvert(ref rightValue, leftValue.GetType()))
                    return valueComparer.Compare(leftValue, rightValue);
            }

            // Convert both sides to string and compare.
            if (TryConvert(ref leftValue, typeof(string)) && TryConvert(ref rightValue, typeof(string)))
                return valueComparer.Compare(leftValue, rightValue);

            InternalLogger.Debug("Cannot find common type for '{0}' and '{1}'", leftValue.GetType(), rightValue.GetType());
            return null;
        }

        private static decimal ConvertToDecimal(object value, TypeCode typeCode, TypeCode otherTypeCode)
        {
            return typeCode == TypeCode.String && otherTypeCode != TypeCode.Decimal
                ? decimal.Parse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture)    // Excludes AllowThousands when integer-values
                : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        }

        private static bool IsFloatingPoint(TypeCode typeCode, TypeCode otherTypeCode)
        {
            return typeCode == TypeCode.Double || typeCode == TypeCode.Single
                || otherTypeCode == TypeCode.Double || otherTypeCode == TypeCode.Single;
        }

        private static bool IsNumericKind(TypeCode typeCode, object value)
        {
            switch (typeCode)
            {
                case TypeCode.Byte:
                case TypeCode.SByte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                    return !(value is Enum);
                case TypeCode.Decimal:
                case TypeCode.Single:
                case TypeCode.Double:
                case TypeCode.String:
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryConvert(ref object val, Type targetType)
        {
            try
            {
                if (targetType == typeof(string))
                    val = Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty;
                else if (targetType == typeof(bool))
                    val = Convert.ToBoolean(val, CultureInfo.InvariantCulture);
                else if (targetType == typeof(LogLevel))
                    val = LogLevel.FromString(Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty);
                else if (targetType == typeof(DateTime))
                    val = Convert.ToDateTime(val, CultureInfo.InvariantCulture);
                else if (targetType.IsEnum && ConversionHelpers.TryParseEnum(Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty, targetType, out var enumValue) && enumValue != null)
                    val = enumValue;
                else if (typeof(IConvertible).IsAssignableFrom(targetType) && val is IConvertible)
                    val = Convert.ChangeType(val, targetType, CultureInfo.InvariantCulture);
                else
                    return false;
                return true;
            }
            catch (Exception ex)
            {
                if (ex.MustBeRethrownImmediately())
                    throw;

                InternalLogger.Debug("conversion of {0} to {1} failed - {2}", val, targetType.Name, ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Get the string representing the current <see cref="ConditionRelationalOperator"/>
        /// </summary>
        /// <returns></returns>
        private string GetOperatorString()
        {
            switch (RelationalOperator)
            {
                case ConditionRelationalOperator.Equal:
                    return "==";

                case ConditionRelationalOperator.NotEqual:
                    return "!=";

                case ConditionRelationalOperator.Greater:
                    return ">";

                case ConditionRelationalOperator.Less:
                    return "<";

                case ConditionRelationalOperator.GreaterOrEqual:
                    return ">=";

                case ConditionRelationalOperator.LessOrEqual:
                    return "<=";

                default:
                    throw new NotSupportedException($"Relational operator {RelationalOperator} is not supported.");
            }
        }
    }
}
