// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using System.Text.Json;
using EchoPhase.Server.Realtime;
using EchoPhase.Server.Services.Realtime;
using EchoPhase.Types.Changes;
using EchoPhase.WebSockets;

namespace EchoPhase.Server.Tests
{
    /// <summary>Every kind of data has its events, in the contract, in the envelope clients read.</summary>
    public class RealtimeDataChangesTests
    {
        private static readonly Guid Id = Guid.Parse("01890000-0000-7000-8000-000000000001");
        private static readonly Guid Stamp = Guid.Parse("01890000-0000-7000-8000-000000000002");

        public static TheoryData<DataKind> Kinds => [.. Enum.GetValues<DataKind>()];

        [Theory]
        [MemberData(nameof(Kinds))]
        public void EachKind_HasAChangeOrARemovalEvent_ThatTheContractLists(DataKind kind)
        {
            var events = new[]
            {
                Try(() => RealtimeDataChanges.Changed(kind, new ItemChangedData(Id, Stamp))),
                Try(() => RealtimeDataChanges.Removed(kind, new ItemRemovedData(Id))),
            }.OfType<object>().ToList();

            Assert.NotEmpty(events);
            foreach (object? e in events)
            {
                Assert.Contains(e.GetType(), RealtimeEvents.All);
                Assert.NotNull(e.GetType().GetCustomAttribute<RealtimeEventAttribute>());
            }
        }

        [Fact]
        public void AChange_IsTheTypeAndTheItemsIdAndStamp_UnderItsNoun()
        {
            string json = JsonSerializer.Serialize(
                RealtimeDataChanges.Changed(DataKind.ApiClient, new ItemChangedData(Id, Stamp)),
                typeof(object), WebSocketService.JsonOptions);

            Assert.Equal(
                $$"""{"apiClient":{"id":"{{Id}}","stamp":"{{Stamp}}"},"type":"api_client.changed"}""",
                json);
        }

        private static object? Try(Func<object> make)
        {
            try
            {
                return make();
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }
    }
}
