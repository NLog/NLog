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

namespace NLog.UnitTests.LayoutRenderers
{
    using System;
    using System.Globalization;
    using System.Text;
    using NLog.Layouts;
    using Xunit;

    public class ScopePropertyTests : NLogTestBase
    {
        [Fact]
        public void ScopePropertyTest()
        {
            // Arrange
            ScopeContext.Clear();
            var logFactory = new LogFactory();
            logFactory.Setup().LoadConfigurationFromXml(@"
            <nlog>
                <targets><target name='debug' type='Debug' layout='${scopeproperty:item=myitem} ${message}' /></targets>
                <rules>
                    <logger name='*' minlevel='Debug' writeTo='debug' />
                </rules>
            </nlog>");
            var logger = logFactory.GetCurrentClassLogger();
            var target = logFactory.Configuration.FindTargetByName<NLog.Targets.DebugTarget>("debug");

            // Act
            using (logger.PushScopeProperty("myitem", "myvalue"))
            {
                logger.Debug("a");
            }

            // Assert
            Assert.Equal("myvalue a", target.LastMessage);
        }

        [Fact]
        public void ScopePropertyFormatTests()
        {
            // Arrange
            ScopeContext.Clear();
            var logFactory = new LogFactory();
            logFactory.Setup().LoadConfigurationFromXml(@"
            <nlog>
                <targets><target name='debug' type='Debug' layout='${scopeproperty:item=myitem:format=@} ${message}' /></targets>
                <rules>
                    <logger name='*' minlevel='Debug' writeTo='debug' />
                </rules>
            </nlog>");
            var logger = logFactory.GetCurrentClassLogger();
            var target = logFactory.Configuration.FindTargetByName<NLog.Targets.DebugTarget>("debug");

            // Act
            using (logger.PushScopeProperty("myitem", new { RequestId = 123 }))
            {
                logger.Debug("a");
            }

            // Assert
            Assert.Equal("{\"RequestId\":123} a", target.LastMessage);
        }

        [Fact]
        public void ScopePropertyRawValue_Int_ShouldReturnRawValue()
        {
            AssertRawScopePropertyValue("RequestId", 42, "42");
        }

        [Fact]
        public void ScopePropertyRawValue_Guid_ShouldReturnRawValue()
        {
            var requestId = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            AssertRawScopePropertyValue("RequestId", requestId, requestId.ToString());
        }

        [Fact]
        public void ScopePropertyRawValue_Decimal_ShouldReturnRawValue()
        {
            var amount = 12.34m;
            AssertRawScopePropertyValue("Amount", amount, amount.ToString(CultureInfo.InvariantCulture));
        }

        [Fact]
        public void ScopePropertyRawValue_DateTime_ShouldReturnRawValue()
        {
            var timestamp = new DateTime(2026, 12, 29, 15, 6, 0, DateTimeKind.Utc);
            AssertRawScopePropertyValue("Timestamp", timestamp, timestamp.ToString(CultureInfo.InvariantCulture));
        }

        [Fact]
        public void ScopePropertyRawValue_TimeSpan_ShouldReturnRawValue()
        {
            var duration = TimeSpan.FromMinutes(90);
            AssertRawScopePropertyValue("Duration", duration, duration.ToString(null, CultureInfo.InvariantCulture));
        }

        [Fact]
        public void ScopePropertyRawValue_DateTimeOffset_ShouldReturnRawValue()
        {
            var timestamp = new DateTimeOffset(2026, 12, 29, 15, 6, 0, TimeSpan.Zero);
            AssertRawScopePropertyValue("Timestamp", timestamp, timestamp.ToString(CultureInfo.InvariantCulture));
        }

        [Fact]
        public void ScopePropertyRawValue_Enum_ShouldReturnRawValue()
        {
            AssertRawScopePropertyValue("Status", SampleStatus.Ready, SampleStatus.Ready.ToString());
        }

        [Fact]
        public void ScopePropertyRawValue_String_ShouldNotReturnRawValue()
        {
            Layout layout = "${scopeproperty:item=RequestId}";
            var logEvent = LogEventInfo.CreateNullEvent();

            using (ScopeContext.PushProperty("RequestId", "abc-123"))
            {
                Assert.Equal("abc-123", layout.Render(logEvent));
                Assert.False(layout.TryGetRawValue(logEvent, out var rawValue));
                Assert.Null(rawValue);
            }
        }

        [Fact]
        public void ScopePropertyRawValue_ComplexType_ShouldNotReturnRawValue()
        {
            Layout layout = "${scopeproperty:item=RequestId}";
            var logEvent = LogEventInfo.CreateNullEvent();
            var complexValue = new StringBuilder("mutable");

            using (ScopeContext.PushProperty("RequestId", complexValue))
            {
                Assert.Equal("mutable", layout.Render(logEvent));
                Assert.False(layout.TryGetRawValue(logEvent, out var rawValue));
                Assert.Null(rawValue);
            }
        }

        [Fact]
        public void ScopePropertyRawValue_Format_ShouldNotReturnRawValue()
        {
            Layout layout = "${scopeproperty:item=RequestId:format=D4}";
            var logEvent = LogEventInfo.CreateNullEvent();

            using (ScopeContext.PushProperty("RequestId", 42))
            {
                Assert.Equal("0042", layout.Render(logEvent));
                Assert.False(layout.TryGetRawValue(logEvent, out var rawValue));
                Assert.Null(rawValue);
            }
        }

        [Fact]
        public void ScopePropertyRawValue_NonDefaultCulture_ShouldNotReturnRawValue()
        {
            Layout layout = "${scopeproperty:item=Amount:culture=de-DE}";
            var logEvent = LogEventInfo.CreateNullEvent();
            var amount = 12.34m;

            using (ScopeContext.PushProperty("Amount", amount))
            {
                Assert.Equal(amount.ToString(CultureInfo.GetCultureInfo("de-DE")), layout.Render(logEvent));
                Assert.False(layout.TryGetRawValue(logEvent, out var rawValue));
                Assert.Null(rawValue);
            }
        }

        [Fact]
        public void ScopePropertyRawValue_MutableStruct_ShouldNotReturnRawValue()
        {
            Layout layout = "${scopeproperty:item=RequestId}";
            var logEvent = LogEventInfo.CreateNullEvent();
            var mutableValue = new MutableFormattableStruct(new StringBuilder("before"));

            using (ScopeContext.PushProperty("RequestId", mutableValue))
            {
                Assert.Equal("before", layout.Render(logEvent));
                Assert.False(layout.TryGetRawValue(logEvent, out var rawValue));
                Assert.Null(rawValue);

                layout.Precalculate(logEvent);
            }

            mutableValue.Builder.Clear();
            mutableValue.Builder.Append("after");

            Assert.Equal("before", layout.Render(logEvent));
            Assert.False(layout.TryGetRawValue(logEvent, out _));
            Assert.True(logEvent.TryGetCachedLayoutValue(layout, out var cachedText));
            Assert.Equal("before", cachedText);
        }

        [Fact]
        public void ScopePropertyRawValue_WhenEmpty_Precalculate_ShouldKeepValueAfterScopeDispose()
        {
            Layout layout = "${scopeproperty:item=RequestId:whenEmpty=none}";
            var logEvent = LogEventInfo.CreateNullEvent();

            using (ScopeContext.PushProperty("RequestId", 42))
            {
                layout.Precalculate(logEvent);
            }

            Assert.Equal("42", layout.Render(logEvent));
        }

        [Fact]
        public void ScopePropertyRawValue_When_Precalculate_ShouldKeepValueAfterScopeDispose()
        {
            Layout layout = "${scopeproperty:item=RequestId:when=1==1}";
            var logEvent = LogEventInfo.CreateNullEvent();

            using (ScopeContext.PushProperty("RequestId", 42))
            {
                layout.Precalculate(logEvent);
            }

            Assert.Equal("42", layout.Render(logEvent));
        }

        [Fact]
        public void ScopePropertyRawValue_WhenAmbientCondition_Precalculate_ShouldKeepValueAfterScopeDispose()
        {
            Layout layout = "${when:when='${scopeproperty:item=Enabled}'=='true':inner=${scopeproperty:item=RequestId}:else=none}";
            var logEvent = LogEventInfo.CreateNullEvent();

            using (ScopeContext.PushProperty("Enabled", "true"))
            using (ScopeContext.PushProperty("RequestId", 42))
            {
                layout.Precalculate(logEvent);
            }

            Assert.Equal("42", layout.Render(logEvent));
        }

        [Fact]
        public void ScopePropertyRawValue_Precalculate_ShouldKeepRawValueAfterScopeDispose()
        {
            Layout layout = "${scopeproperty:item=RequestId}";
            var logEvent = LogEventInfo.CreateNullEvent();
            var requestId = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

            using (ScopeContext.PushProperty("RequestId", requestId))
            {
                layout.Precalculate(logEvent);
            }

            Assert.Equal(requestId.ToString(), layout.Render(logEvent));
            Assert.True(layout.TryGetRawValue(logEvent, out var rawValue));
            Assert.Equal(requestId, rawValue);
            Assert.True(logEvent.TryGetCachedLayoutValue(layout, out var cachedValue));
            Assert.Equal(requestId, cachedValue);
        }

        [Fact]
        public void ScopePropertyRawValue_Precalculate_DateTime_ShouldRenderInvariantAfterScopeDispose()
        {
            Layout layout = "${scopeproperty:item=Timestamp}";
            var logEvent = LogEventInfo.CreateNullEvent();
            var timestamp = new DateTime(2026, 12, 29, 15, 6, 0, DateTimeKind.Utc);
            var originalCulture = CultureInfo.CurrentCulture;

            using (ScopeContext.PushProperty("Timestamp", timestamp))
            {
                layout.Precalculate(logEvent);
            }

            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal(timestamp.ToString(CultureInfo.InvariantCulture), layout.Render(logEvent));
                Assert.True(layout.TryGetRawValue(logEvent, out var rawValue));
                Assert.Equal(timestamp, rawValue);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        private static void AssertRawScopePropertyValue(string itemName, object expectedRawValue, string expectedRenderedValue)
        {
            Layout layout = "${scopeproperty:item=" + itemName + "}";
            var logEvent = LogEventInfo.CreateNullEvent();

            using (ScopeContext.PushProperty(itemName, expectedRawValue))
            {
                Assert.Equal(expectedRenderedValue, layout.Render(logEvent));
                Assert.True(layout.TryGetRawValue(logEvent, out var rawValue));
                Assert.Equal(expectedRawValue, rawValue);
                Assert.IsType(expectedRawValue.GetType(), rawValue);
            }
        }

        private enum SampleStatus
        {
            Ready
        }

        private struct MutableFormattableStruct : IFormattable
        {
            public MutableFormattableStruct(StringBuilder builder)
            {
                Builder = builder;
            }

            public StringBuilder Builder { get; }

            public override string ToString()
            {
                return Builder.ToString();
            }

            public string ToString(string format, IFormatProvider formatProvider)
            {
                return Builder.ToString();
            }
        }
    }
}
