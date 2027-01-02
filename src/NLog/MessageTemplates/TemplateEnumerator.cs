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

namespace NLog.MessageTemplates
{
    using System;
    using System.Diagnostics;
    using System.Linq;
    using NLog.Internal;

    /// <summary>
    /// Enumerates the literal and placeholder parts of a message template.
    /// </summary>
    internal struct TemplateEnumerator
    {
        private static readonly char[] PlaceHolderDelimiters = { '}', ':', ',' };
        private static readonly char[] TextDelimiters = { '{', '}' };

        private readonly string _template;
        private readonly int _length;
        private int _position;
        private int _literalLength;
        private Literal _currentLiteral;
        private PlaceHolder _currentHole;
        private const short Zero = 0;

        /// <summary>
        /// Parse a template.
        /// </summary>
        /// <param name="template">Template to be parsed.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="template"/> is null.</exception>
        /// <returns>Template, never null</returns>
        public TemplateEnumerator(string template)
        {
            _template = Guard.ThrowIfNull(template);
            _length = _template.Length;
            _currentLiteral = default(Literal);
            _currentHole = default(PlaceHolder);
            _position = 0;
            _literalLength = 0;
        }

        public readonly string Template => _template;

        /// <summary>Gets the Literal part of the current element.</summary>
        public readonly Literal CurrentLiteral => _currentLiteral;

        /// <summary>Returns true when the current element contains a placeholder.</summary>
        public readonly bool HasCurrentHole => _currentLiteral.Skip != Zero;

        /// <summary>Gets the placeholder information for the current element. Only valid when <see cref="HasCurrentHole"/> is true.</summary>
        public readonly PlaceHolder CurrentHole => _currentHole;

        /// <summary>Returns true when the current element might be part of a positional template (e.g. "{0}").</summary>
        public readonly bool MaybePositionalTemplate => _currentLiteral.Skip != Zero && _currentHole.Index != -1 && _currentHole.CaptureType == CaptureType.Normal;

        /// <summary>
        /// Restarts the enumerator of the template
        /// </summary>
        public void Reset()
        {
            _position = 0;
            _literalLength = 0;
            _currentLiteral = default(Literal);
            _currentHole = default(PlaceHolder);
        }

        /// <summary>
        /// Moves to the next literal/placeholder in the template
        /// </summary>
        /// <returns>Found new element [true/false]</returns>
        public bool MoveNext()
        {
            try
            {
                while (_position < _length)
                {
                    char c = Peek();
                    if (c == '{')
                    {
                        ParseOpenBracketPart();
                        return true;
                    }
                    else if (c == '}')
                    {
                        ParseCloseBracketPart();
                        return true;
                    }
                    else
                        ParseTextPart();
                }
                if (_literalLength != 0)
                {
                    AddLiteral();
                    return true;
                }
                return false;
            }
            catch (IndexOutOfRangeException)
            {
                throw new TemplateParserException("Unexpected end of template.", _position, _template);
            }
        }

        private void AddLiteral()
        {
            _currentLiteral = new Literal(_literalLength, Zero);
            _currentHole = default(PlaceHolder);
            _literalLength = 0;
        }

        private void ParseTextPart()
        {
            var i = _template.IndexOfAny(TextDelimiters, _position);
            if (i < 0)
            {
                _literalLength = _length - _position;
                _position = _length;
            }
            else
            {
                _literalLength = i - _position;
                _position = i;
            }
        }

        private void ParseOpenBracketPart()
        {
            Skip('{');
            char c = Peek();
            switch (c)
            {
                case '{':
                    Skip('{');
                    _literalLength++;
                    AddLiteral();
                    return;
                case '@':
                    Skip('@');
                    ParsePlaceHolder(CaptureType.Serialize);
                    return;
                case '$':
                    Skip('$');
                    ParsePlaceHolder(CaptureType.Stringify);
                    return;
                default:
                    ParsePlaceHolder(CaptureType.Normal);
                    return;
            }
        }

        private void ParseCloseBracketPart()
        {
            Skip('}');
            if (Read() != '}')
                throw new TemplateParserException("Unexpected '}}' ", _position - 2, _template);
            _literalLength++;
            AddLiteral();
        }

        private void ParsePlaceHolder(CaptureType type)
        {
            int literalOffset = -_position + (type == CaptureType.Normal ? 1 : 2); // Account for skipped '{', '{$' or '{@'
            string name = ParseName(out var parameterIndex, out var alignment, out var format);
            Skip('}');

            _currentLiteral = new Literal(_literalLength, _position + literalOffset);
            _currentHole = new PlaceHolder(name, format, type, (short)parameterIndex, alignment);
            _literalLength = 0;
        }

        private string ParseName(out int parameterIndex, out short alignment, out string? format)
        {
            parameterIndex = -1;

            char c = Peek();
            // If the name matches /^\d+ *$/ we consider it positional
            if (c >= '0' && c <= '9')
            {
                int start = _position;
                int parsedIndex = ReadUnsignedInt(c);
                c = Peek();
                if (c == '}' || c == ':' || c == ',')
                {
                    parameterIndex = parsedIndex;
                    ParseAlignmentAndFormat(c, out alignment, out format);
                    return ParameterIndexToString(parameterIndex);
                }

                if (c == ' ')
                {
                    SkipSpaces();
                    c = Peek();
                    if (c == '}' || c == ':' || c == ',')
                        parameterIndex = parsedIndex;
                }

                _position = start;
            }

            string placeHolderName = ReadUntil(PlaceHolderDelimiters);
            ParseAlignmentAndFormat(Peek(), out alignment, out format);
            return placeHolderName;
        }

        private void ParseAlignmentAndFormat(char c, out short alignment, out string? format)
        {
            if (c == ',')
            {
                alignment = ParseAlignment();
                c = Peek();
            }
            else
            {
                alignment = 0;
            }
            format = c == ':' ? ParseFormat() : null;
        }

        private static string ParameterIndexToString(int parameterIndex)
        {
            switch (parameterIndex)
            {
                case 0: return "0";
                case 1: return "1";
                case 2: return "2";
                case 3: return "3";
                case 4: return "4";
                case 5: return "5";
                case 6: return "6";
                case 7: return "7";
                case 8: return "8";
                case 9: return "9";
            }

            return parameterIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Parse format after placeHolder name/index. Handle the escaped { and } in the format. Don't read the last }
        /// </summary>
        /// <returns></returns>
        private string ParseFormat()
        {

            Skip(':');
            string format = ReadUntil(TextDelimiters);
            while (true)
            {
                var c = Read();

                switch (c)
                {
                    case '}':
                        {
                            if (_position < _length && Peek() == '}')
                            {
                                //this is an escaped } and need to be added to the format.
                                Skip('}');
                                format += "}";
                            }
                            else
                            {
                                //done. unread the '}' .
                                _position--;
                                //done
                                return format;
                            }
                            break;
                        }
                    case '{':
                        {
                            //we need a second {, otherwise this format is wrong.
                            var next = Peek();
                            if (next == '{')
                            {
                                //this is an escaped } and need to be added to the format.
                                Skip('{');
                                format += "{";
                            }
                            else
                            {
                                throw new TemplateParserException($"Expected '{{' but found '{next}' instead in format.",
                                    _position, _template);
                            }

                            break;
                        }
                }

                format += ReadUntil(TextDelimiters);
            }
        }

        private short ParseAlignment()
        {
            Skip(',');
            SkipSpaces();
            int i = ReadSignedInt();
            if (i < short.MinValue || i > short.MaxValue)
                i = 0;  // Ignore invalid alignment, as likely mistake in the template.
            SkipSpaces();
            char next = Peek();
            if (next != ':' && next != '}')
                throw new TemplateParserException($"Expected ':' or '}}' but found '{next}' instead.", _position, _template);
            return (short)i;
        }

        private char Peek() => _template[_position];

        private char Read() => _template[_position++];

        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        private void Skip(char c)
        {
            // Can be out of bounds, but never in correct use (expects a required char).
            Debug.Assert(_template[_position] == c);
            _position++;
        }

        private void SkipSpaces()
        {
            // Can be out of bounds, but never in correct use (inside a placeHolder).
            while (_template[_position] == ' ') _position++;
        }

        private int ReadSignedInt()
        {
            char c = Peek();

            bool negative = c == '-';
            if (negative)
            {
                _position++;
                c = Peek();
            }

            if (c < '0' || c > '9')
                throw new TemplateParserException("Integer value expected", _position, _template);

            int i = ReadUnsignedInt(c);
            return negative ? -i : i;
        }

        private int ReadUnsignedInt(char c)
        {
            int i = c - '0';
            _position++;
            c = Peek();
            if (c < '0' || c > '9')
                return i;

            for (int x = 1; x < 10; x++)
            {
                i = i * 10 + (c - '0');
                _position++;
                c = Peek();
                if (c < '0' || c > '9')
                    return i;
            }

            throw new TemplateParserException("Integer value has too many digits", _position, _template);
        }

        private string ReadUntil(char[] search)
        {
            int i = _template.IndexOfAny(search, _position);
            if (i < 0)
            {
                var formattedChars = string.Join(", ", search.Select(c => string.Concat("'", c.ToString(), "'")).ToArray());
                throw new TemplateParserException($"Reached end of template while expecting one of {formattedChars}.", _position, _template);
            }
            int start = _position;
            var length = i - _position;
            _position = i;
            return _template.Substring(start, length);
        }
    }
}
