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

namespace NLog.Layouts
{
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using NLog.Config;
    using NLog.Internal;

    /// <summary>
    /// A specialized layout that renders CSV-formatted events.
    /// </summary>
    /// <remarks>
    /// <para>
    /// If <see cref="LayoutWithHeaderAndFooter.Header"/> is set, then the header generation with column names will be disabled.
    /// </para>
    /// <a href="https://github.com/NLog/NLog/wiki/CsvLayout">See NLog Wiki</a>
    /// </remarks>
    /// <seealso href="https://github.com/NLog/NLog/wiki/CsvLayout">Documentation on NLog Wiki</seealso>
    [Layout("CsvLayout")]
    [ThreadAgnostic]
    [AppDomainFixedOutput]
    public class CsvLayout : LayoutWithHeaderAndFooter
    {
        private string _actualColumnDelimiter;
        private string _doubleQuoteChar;
        private char[] _quotableCharacters;
        private Layout[]? _precalculateLayouts;

        /// <summary>
        /// Initializes a new instance of the <see cref="CsvLayout"/> class.
        /// </summary>
        public CsvLayout()
        {
            Layout = this;
            Header = new CsvHeaderLayout(this);
            Footer = null;
            ResolveQuoteChars(QuoteChar, out _actualColumnDelimiter, out _doubleQuoteChar, out _quotableCharacters);
        }

        /// <summary>
        /// Gets the array of parameters to be passed.
        /// </summary>
        /// <docgen category='Layout Options' order='10' />
        [ArrayParameter(typeof(CsvColumn), "column")]
        public IList<CsvColumn> Columns => _columns;
        private readonly List<CsvColumn> _columns = new List<CsvColumn>();

        /// <summary>
        /// Gets or sets a value indicating whether CSV should include header.
        /// </summary>
        /// <remarks>Default: <see langword="true"/></remarks>
        /// <docgen category='Layout Options' order='10' />
        public bool WithHeader { get; set; } = true;

        /// <summary>
        /// Gets or sets the column delimiter.
        /// </summary>
        /// <remarks>Default: <see cref="CsvColumnDelimiterMode.Auto"/></remarks>
        /// <docgen category='Layout Options' order='10' />
        public CsvColumnDelimiterMode Delimiter { get; set; } = CsvColumnDelimiterMode.Auto;

        /// <summary>
        /// Gets or sets the quoting mode.
        /// </summary>
        /// <remarks>Default: <see cref="CsvQuotingMode.Auto"/></remarks>
        /// <docgen category='Layout Options' order='10' />
        public CsvQuotingMode Quoting { get; set; } = CsvQuotingMode.Auto;

        /// <summary>
        /// Gets or sets the quote Character.
        /// </summary>
        /// <remarks>Default: <c>&quot;</c></remarks>
        /// <docgen category='Layout Options' order='10' />
        public string QuoteChar { get; set; } = "\"";

        /// <summary>
        /// Gets or sets the custom column delimiter value (valid when <see cref="Delimiter"/> is set to <see cref="CsvColumnDelimiterMode.Custom"/>).
        /// </summary>
        /// <remarks>Default: <see cref="string.Empty"/></remarks>
        /// <docgen category='Layout Options' order='10' />
        public string CustomColumnDelimiter { get; set; } = string.Empty;

        /// <inheritdoc/>
        protected override void InitializeLayout()
        {
            if (!WithHeader)
            {
                Header = null;
            }

            base.InitializeLayout();

            ResolveQuoteChars(QuoteChar, out _actualColumnDelimiter, out _doubleQuoteChar, out _quotableCharacters);

            _precalculateLayouts = ResolveLayoutPrecalculation(_columns.Select(cln => cln.Layout));

            foreach (var csvColumn in _columns)
            {
                if (string.IsNullOrEmpty(csvColumn.Name))
                    throw new NLogConfigurationException("CsvLayout: Contains invalid CsvColumn with unassigned Name-property");
            }
        }

        private void ResolveQuoteChars(string quoteChar, out string actualColumnDelimiter, out string doubleQuoteChar, out char[] quotableCharacters)
        {
            actualColumnDelimiter = ResolveColumnDelimiter(Delimiter);
            quotableCharacters = (quoteChar + "\r\n" + actualColumnDelimiter).ToCharArray();
            doubleQuoteChar = quoteChar + quoteChar;
        }

        private string ResolveColumnDelimiter(CsvColumnDelimiterMode delimiter)
        {
            switch (delimiter)
            {
                case CsvColumnDelimiterMode.Auto:
                    return CultureInfo.CurrentCulture.TextInfo.ListSeparator;

                case CsvColumnDelimiterMode.Comma:
                    return ",";

                case CsvColumnDelimiterMode.Semicolon:
                    return ";";

                case CsvColumnDelimiterMode.Pipe:
                    return "|";

                case CsvColumnDelimiterMode.Tab:
                    return "\t";

                case CsvColumnDelimiterMode.Space:
                    return " ";

                case CsvColumnDelimiterMode.Custom:
                    return string.IsNullOrEmpty(CustomColumnDelimiter) ? ";" : CustomColumnDelimiter;
            }

            return ";";
        }

        /// <inheritdoc/>
        protected override void CloseLayout()
        {
            _precalculateLayouts = null;
            base.CloseLayout();
        }

        internal override void PrecalculateBuilder(LogEventInfo logEvent, StringBuilder resultBuilder)
        {
            PrecalculateBuilderInternal(logEvent, resultBuilder, _precalculateLayouts);
        }

        /// <inheritdoc/>
        protected override string GetFormattedMessage(LogEventInfo logEvent)
        {
            return RenderAllocateBuilder(logEvent);
        }

        /// <inheritdoc/>
        protected override void RenderFormattedMessage(LogEventInfo logEvent, StringBuilder destination)
        {
            bool initialColumn = true;
            foreach (var csvColumn in _columns)
            {
                RenderColumnLayout(logEvent, csvColumn.Layout, csvColumn.SimpleStringValue, csvColumn._quoting ?? Quoting, destination, initialColumn);
                initialColumn = false;
            }
        }

        private void RenderColumnLayout(LogEventInfo logEvent, Layout columnLayout, INoAllocationStringValueRenderer? stringValueRenderer, CsvQuotingMode quoting, StringBuilder target, bool initialColumn)
        {
            if (!initialColumn)
            {
                target.Append(_actualColumnDelimiter);
            }

            if (quoting == CsvQuotingMode.All)
            {
                target.Append(QuoteChar);
            }

            if (stringValueRenderer != null && quoting != CsvQuotingMode.Nothing)
            {
                string? columnValue = stringValueRenderer.GetFormattedStringNoAllocation(logEvent);
                if (columnValue != null)
                {
                    AppendStringValue(columnValue, quoting, target);
                    return;
                }
            }

            int orgLength = target.Length;
            columnLayout.Render(logEvent, target);
            if (orgLength != target.Length && ColumnValueRequiresQuotes(quoting, target, orgLength))
            {
                string columnValue = target.ToString(orgLength, target.Length - orgLength);
                target.Length = orgLength;
                AppendQuotedStringValue(columnValue, quoting, target);
            }
            else
            {
                if (quoting == CsvQuotingMode.All)
                    target.Append(QuoteChar);
            }
        }

        private void AppendStringValue(string columnValue, CsvQuotingMode quoting, StringBuilder resultBuilder)
        {
            var quoteCharIndex = quoting == CsvQuotingMode.All ? columnValue.IndexOf(QuoteChar, System.StringComparison.Ordinal) : columnValue.IndexOfAny(_quotableCharacters);
            if (quoteCharIndex >= 0)
            {
                AppendQuotedStringValue(columnValue, quoting, resultBuilder);
            }
            else
            {
                resultBuilder.Append(columnValue);
                if (quoting == CsvQuotingMode.All)
                    resultBuilder.Append(QuoteChar);
            }
        }

        private void AppendQuotedStringValue(string columnValue, CsvQuotingMode quoting, StringBuilder resultBuilder)
        {
            if (quoting != CsvQuotingMode.All)
            {
                resultBuilder.Append(QuoteChar);
            }
            resultBuilder.Append(columnValue.Replace(QuoteChar, _doubleQuoteChar));
            resultBuilder.Append(QuoteChar);
        }

        /// <summary>
        /// Get the headers with the column names.
        /// </summary>
        /// <returns></returns>
        private void RenderHeader(StringBuilder sb)
        {
            LogEventInfo logEvent = LogEventInfo.CreateNullEvent();

            bool initialColumn = true;
            foreach (var csvColumn in _columns)
            {
                var columnLayout = Layout.FromLiteral(csvColumn.Name);
                columnLayout.Initialize(LoggingConfiguration);
                RenderColumnLayout(logEvent, columnLayout, null, csvColumn._quoting ?? Quoting, sb, initialColumn);
                initialColumn = false;
            }
        }

        private bool ColumnValueRequiresQuotes(CsvQuotingMode quoting, StringBuilder sb, int startPosition)
        {
            switch (quoting)
            {
                case CsvQuotingMode.Nothing:
                    return false;

                case CsvQuotingMode.All:
                    if (QuoteChar.Length == 1)
                        return sb.IndexOf(QuoteChar[0], startPosition) >= 0;
                    else
                        return sb.IndexOfAny(_quotableCharacters, startPosition) >= 0;

                case CsvQuotingMode.Auto:
                default:
                    return sb.IndexOfAny(_quotableCharacters, startPosition) >= 0;
            }
        }

        /// <summary>
        /// Header with column names for CSV layout.
        /// </summary>
        [ThreadAgnostic]
        [AppDomainFixedOutput]
        internal sealed class CsvHeaderLayout : Layout
        {
            private readonly CsvLayout _parent;
            private string? _headerOutput;

            /// <summary>
            /// Initializes a new instance of the <see cref="CsvHeaderLayout"/> class.
            /// </summary>
            /// <param name="parent">The parent.</param>
            public CsvHeaderLayout(CsvLayout parent)
            {
                _parent = parent;
            }

            /// <inheritdoc/>
            protected override void InitializeLayout()
            {
                _headerOutput = null;
                base.InitializeLayout();
            }

            private string GetHeaderOutput()
            {
                return _headerOutput ?? (_headerOutput = BuilderHeaderOutput());
            }

            private string BuilderHeaderOutput()
            {
                StringBuilder sb = new StringBuilder();
                _parent.RenderHeader(sb);
                return sb.ToString();
            }

            internal override void PrecalculateBuilder(LogEventInfo logEvent, StringBuilder resultBuilder)
            {
                // Precalculation and caching is not needed
            }

            /// <inheritdoc/>
            protected override string GetFormattedMessage(LogEventInfo logEvent)
            {
                return GetHeaderOutput();
            }

            /// <inheritdoc/>
            protected override void RenderFormattedMessage(LogEventInfo logEvent, StringBuilder destination)
            {
                destination.Append(GetHeaderOutput());
            }
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return ToStringWithNestedItems(_columns, c => c.Name);
        }
    }
}
