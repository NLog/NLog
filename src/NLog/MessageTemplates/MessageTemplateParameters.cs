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
    using System.Collections;
    using System.Collections.Generic;
    using NLog.Common;
    using NLog.Internal;

    /// <summary>
    /// Parameters extracted from parsing <see cref="LogEventInfo.Message"/> as MessageTemplate
    /// </summary>
    public sealed class MessageTemplateParameters : IEnumerable<MessageTemplateParameter>
    {
        internal static readonly MessageTemplateParameters Empty = new MessageTemplateParameters(string.Empty, ArrayHelper.Empty<object>());

        private readonly IList<MessageTemplateParameter> _parameters;

        /// <inheritDoc/>
        public IEnumerator<MessageTemplateParameter> GetEnumerator() { return _parameters.GetEnumerator(); }

        /// <inheritDoc/>
        IEnumerator IEnumerable.GetEnumerator() { return _parameters.GetEnumerator(); }

        /// <summary>
        /// Gets the parameters at the given index
        /// </summary>
        public MessageTemplateParameter this[int index] => _parameters[index];

        /// <summary>
        /// Number of parameters
        /// </summary>
        public int Count => _parameters.Count;

        /// <summary>Indicates whether the template should be interpreted as positional
        /// (all placeholders are numbers) or named.</summary>
        public bool IsPositional { get; }

        /// <summary>
        /// Indicates whether the template was parsed successful, and there are no unmatched parameters
        /// </summary>
        internal bool IsValidTemplate { get; }

        /// <summary>
        /// Constructor for parsing the message template with parameters
        /// </summary>
        /// <param name="message"><see cref="LogEventInfo.Message"/> including any parameter placeholders</param>
        /// <param name="parameters">All <see cref="LogEventInfo.Parameters"/></param>
        internal MessageTemplateParameters(string message, object?[] parameters)
        {
            if (parameters is null || parameters.Length == 0)
            {
                _parameters = ArrayHelper.Empty<MessageTemplateParameter>();
                IsValidTemplate = true;
            }
            else
            {
                _parameters = ParseMessageTemplate(message, parameters, out var isPositional, out var isValidTemplate);
                IsPositional = isPositional;
                IsValidTemplate = isValidTemplate;
            }
        }

        /// <summary>
        /// Constructor for named parameters that already has been parsed
        /// </summary>
        internal MessageTemplateParameters(IList<MessageTemplateParameter> templateParameters)
        {
            _parameters = templateParameters ?? ArrayHelper.Empty<MessageTemplateParameter>();
            IsValidTemplate = true;
        }

        /// <summary>
        /// Create MessageTemplateParameter from <paramref name="parameters"/>
        /// </summary>
        private static List<MessageTemplateParameter> ParseMessageTemplate(string template, object?[] parameters, out bool isPositional, out bool isValidTemplate)
        {
            isPositional = true;
            isValidTemplate = true;

            List<MessageTemplateParameter> templateParameters = new List<MessageTemplateParameter>(parameters.Length);

            try
            {
                short placeHolderIndex = 0;
                TemplateEnumerator templateEnumerator = new TemplateEnumerator(template);
                while (templateEnumerator.MoveNext())
                {
                    if (!templateEnumerator.HasCurrentHole)
                        continue;

                    var placeHolder = templateEnumerator.CurrentHole;
                    if (placeHolder.Index != -1 && isPositional)
                    {
                        placeHolderIndex = GetMaxPlaceHolderIndex(placeHolderIndex, placeHolder.Index);
                        var value = GetParameterValueSafe(parameters, placeHolder.Index, ref isValidTemplate);
                        templateParameters.Add(new MessageTemplateParameter(placeHolder.Name, value, placeHolder.Format, placeHolder.CaptureType));
                    }
                    else
                    {
                        if (placeHolderIndex != 0 && isPositional)
                        {
                            // rewind and try again
                            isPositional = false;
                            templateEnumerator = new TemplateEnumerator(template);
                            placeHolderIndex = 0;
                            templateParameters.Clear();
                            continue;
                        }

                        isPositional = false;
                        var value = GetParameterValueSafe(parameters, placeHolderIndex, ref isValidTemplate);
                        templateParameters.Add(new MessageTemplateParameter(placeHolder.Name, value, placeHolder.Format, placeHolder.CaptureType));
                        placeHolderIndex++;
                    }
                }

                if (isPositional)
                {
                    if (templateParameters.Count < parameters.Length || placeHolderIndex != parameters.Length)
                    {
                        isValidTemplate = false;
                    }
                }
                else
                {
                    if (templateParameters.Count != parameters.Length)
                    {
                        isValidTemplate = false;
                    }
                }

                return templateParameters;
            }
            catch (Exception ex)
            {
                isValidTemplate = false;
                InternalLogger.Warn(ex, "Error when parsing a message.");
                return templateParameters;
            }
        }

        private static short GetMaxPlaceHolderIndex(short maxPlaceHolderIndex, short placeHolderIndex)
        {
            if (maxPlaceHolderIndex == 0)
                maxPlaceHolderIndex++;
            if (maxPlaceHolderIndex <= placeHolderIndex)
            {
                maxPlaceHolderIndex = placeHolderIndex;
                maxPlaceHolderIndex++;
            }
            return maxPlaceHolderIndex;
        }

        private static object? GetParameterValueSafe(object?[] parameters, short placeHolderIndex, ref bool isValidTemplate)
        {
            if (parameters.Length > placeHolderIndex)
            {
                return parameters[placeHolderIndex];
            }
            isValidTemplate = false;
            return null;
        }
    }
}
