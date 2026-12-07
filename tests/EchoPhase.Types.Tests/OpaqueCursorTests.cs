// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Types.Paging;

namespace EchoPhase.Types.Tests
{
    /// <summary>The one cursor form: values in, the same values out; anything else is no cursor.</summary>
    public class OpaqueCursorTests
    {
        [Fact]
        public void TheValues_ComeBackAsTheyWent()
        {
            var time = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
            var id = Guid.NewGuid();

            string cursor = OpaqueCursor.Encode("1", OpaqueCursor.Time(time), id.ToString("N"));

            Assert.True(OpaqueCursor.Decode(cursor, 3) is ["1", var t, var i]
                && OpaqueCursor.Time(t) == time && OpaqueCursor.Id(i) == id);
            Assert.DoesNotContain('=', cursor);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not a cursor!")]
        [InlineData("MQ")] // "1": one value where three are wanted
        public void AnythingElse_IsNoCursor(string? cursor)
        {
            Assert.Null(OpaqueCursor.Decode(cursor, 3));
        }

        [Theory]
        [InlineData("-1")]
        [InlineData("x")]
        [InlineData("99999999999999999999")]
        public void AValueThatIsNoTime_IsNull(string value)
        {
            Assert.Null(OpaqueCursor.Time(value));
            Assert.Null(OpaqueCursor.Id(value));
        }

        [Fact]
        public void TheIdAndTheFlagTimeIdCursors_ReadBackWhatTheyHold_AndRefuseEachOther()
        {
            var id = Guid.NewGuid();
            var at = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc).AddTicks(7);

            Assert.Equal(id, OpaqueCursor.IdOf(OpaqueCursor.OfId(id)));
            Assert.Equal((true, at, id), OpaqueCursor.FlagTimeIdOf(OpaqueCursor.OfFlagTimeId(true, at, id)));
            Assert.Null(OpaqueCursor.IdOf(OpaqueCursor.OfFlagTimeId(false, at, id)));
            Assert.Null(OpaqueCursor.FlagTimeIdOf(OpaqueCursor.OfId(id)));
            Assert.Null(OpaqueCursor.FlagTimeIdOf(OpaqueCursor.Encode("2", OpaqueCursor.Time(at), id.ToString("N"))));
        }
    }
}
