# 0004. A per-user event log in Scylla, replayed when a client reconnects

- Status: Accepted
- Date: 2026-12-05

## Context

Gateway events went out through Redis Pub/Sub, which keeps nothing. A
client without an open socket at that moment (a network drop, a laptop
waking up, a deploy, which closes every socket) never got the event. The
webapp only learned about it on its next refetch: a run that finished
during a drop stayed "running" on screen. The webapp now refetches what
its realtime rules keep current after each reconnect (webapp ADR 0016),
but that costs a request per open list every time, even when nothing
happened.

## Decision

- Every event sent to users (`SendMessageToUsersAsync`) gets an `id` and
  is written to `user_events` before it is published: one row per
  recipient, partition `user_id`, clustering `id` ascending, the JSON as
  sent and the intents it needs. Rows expire after 24 hours (TTL on
  write), and the table uses TimeWindowCompactionStrategy with one-hour
  windows, so expired data leaves as whole SSTables.
- The id is a UUIDv7 made by the server when it sends: no round trip, and
  its bytes sort in time order, as ScyllaDB's `uuid` type compares two
  version 7 ids. Ids of one millisecond rise in the order they are made
  within a process, so `started` and `completed` of one run replay in
  order. (The todo named `timeuuid`; UUIDv7 is what the project already
  uses for notifications and runs, and gives the same order.)
- A failed write is logged and the event is still published: the live
  path does not depend on the log. The server remembers when the log
  missed an event of each user (in memory, for the log's time to live), and
  a replay from before that time answers `resync` instead of silently
  lacking the event. (Added 2026-12-07, after a review.)
- The handshake takes `lastEventId`. For a shared connection, the server
  holds live events, reads the log from 5 seconds before that id, sends
  the ack, then the missed events in `Replay` messages (op 10, 100 per
  message), then the held events, and goes live. The ack carries
  `resync: true` instead when the id is older than the TTL, more than 500
  events came since, or the log cannot be read; and a `cursor`, the id
  where the client stands, for a client that has handled no event yet.
- The 5 second overlap covers rows that become visible out of id order and
  clock skew between replicas. The client drops events it has seen, by id.
- Not logged: `block_run.progress` (up to four a second, corrected by the
  completed event), role messages and broadcasts (none exist; a shared
  feed read on replay would be the right shape), and shard pools get no
  replay (bots resume from the API).

## Alternatives considered

- **A per-user counter in Valkey** (`INCR`) for ids. It has the same
  visibility problem (11 can be written before 10) and adds a second store
  whose values must survive restarts.
- **Redis Streams instead of Scylla.** Valkey is a cache here, run without
  guarantees for its data; the events belong with the other per-user data
  that expires (notifications, runs).
- **A longer TTL (7 days).** The log only needs to cover short drops; after
  a day, a refresh is cheaper than replaying a day of stale events.
- **Refetch on every reconnect, no log.** Simple, already there as the
  fallback, but it costs a request per open query for every short drop and
  every deploy.

## Consequences

- A client that reconnects within a day, with fewer than 500 events
  missed, gets them in order and needs no refetch.
- Each event to a user costs one write per recipient. The log is written
  before publishing, so a slow Scylla delays live delivery by that write.
- `resync` stays a part of the protocol: the webapp's refresh after a
  reconnect becomes its handler.
- The replay, the ids, `cursor` and `resync` belong in the AsyncAPI
  description of the gateway when it is written.
