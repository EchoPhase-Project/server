# The API

This file tells how to write services, endpoints, and the API contract.

## Results and errors

Services return `IServiceResult` or `IServiceResult<T>`
(`EchoPhase.Types/Result`). They do not throw exceptions. Use `Success` and
`Failure`. Use `Map` and `Bind` to chain steps: after a failure, the
subsequent steps do not run. Exceptions are for bugs only. Do not use them
for results that the caller must handle.

An error has a stable code and a message. Codes are `const string` values in
the `*Errors` class of the area (`AuthErrors`, `ApiClientErrors`,
`BlockRunErrors`). If a code in `ErrorCodes` (`NotFound`, `Invalid`,
`Conflict`, `Forbidden`…) has the same meaning, use it again. Clients use the
codes in their logic. Thus, do not change the name of a released code.

## An API endpoint

Use an existing controller as the reference
(`Controllers/Api/v1/Storage/StorageController.cs`):

- The controller derives from `ApiControllerBase`. It is in
  `Controllers/Api/v1/<Area>/`.
- Request and response types are `sealed record` types with `/// <param>` docs
  and validation attributes.
- Each action has `[RequirePermission(Resources.X, Permissions.Y)]`. Each
  action that changes data also has `[ValidateAntiForgery]`.
- Each status code has `[ProducesResponseType]`. Errors use `ErrorBody`.
- Each action gives its `CancellationToken` to the calls that it makes.

## Gateway events

- Write each gateway event as a `sealed record` with
  `[RealtimeEvent(type, intent)]` in `Server/Realtime/` (`RealtimeEvents.cs`,
  or `DataChangeEvents.cs` for a change of the data).
  Add it to `RealtimeEvents.All`. Do not send an anonymous object.
  The OpenAPI and AsyncAPI documents use only this list.
- Write `/// <param>` docs for the record and its data. These docs become
  the descriptions in the two documents.
- Do not change the wire shape of a released event. `RealtimeEventsTests`
  compares the JSON with the shape that clients read.
- If a save changes an item that a page shows, call `IDataChangeEvents`
  (`EchoPhase.Types.Changes`) after the save. Do not call it before the
  save or after a failed save. Give it the users who may read the item. The
  host then sends `<noun>.changed` or `<noun>.removed` to their other tabs
  and devices.
- These events contain the id and the stamp only. Each user then reads the
  item with their own access. Thus, an event cannot show data to a user who
  may not see it.
- If you add a kind of data, add it to `DataKind`, add its records to
  `DataChangeEvents.cs`, and map it in `RealtimeDataChanges`.
  `RealtimeDataChangesTests` fails if a kind has no event.
- Run `mise run asyncapi` to export `artifacts/asyncapi.json`. The task
  exports `artifacts/openapi.json` first, because the AsyncAPI payloads refer
  to its schemas.
- To examine the document, run `mise run asyncapi:validate`. This task needs
  Node.js 24.11 or newer. The GitHub `Tests` workflow runs the same check.

## Idempotent actions

ADR [0001](../adr/0001-idempotency-keys.md) tells why these rules apply.

- If an action creates or starts something (a run, a retry, an import, a
  workflow, a package, an install, a note, an upload), give it
  `[Idempotent]`. A client that retries after a lost answer then does not
  make the item two times.
- Do not give `[Idempotent]` to an action whose answer holds a secret (a new
  API client). The filter keeps the answer in Valkey.
- Give such an action `[ProducesResponseType<ErrorBody>]` for 409 and 422.
  The filter returns 409 for a repeat while the first request runs, and 422
  for the same key with another body. `ResponseTypeTests` fails if one is
  missing.
- Do not give `[Idempotent]` to an action that streams its response (a file
  download) or that answers more than 256 KiB. The filter keeps the response
  only up to that size.
- Do not give `[Idempotent]` to PUT or DELETE. The concurrency stamp and the
  404 of a repeat already protect them.
- For a webhook, use `[Idempotent(IdempotencySource.Webhook)]`. The key is
  the header that the trigger names (`deliveryIdHeader`). The filter reads
  it only after the secret is correct. Thus, a request without the secret
  cannot block a delivery.

`Failure(error)` changes a service failure into a response.
`ApiControllerBase.StatusFor` sets the status code. **If a new error code must
not return 400, add its case to `StatusFor`.** If you do not add it, the code
returns 400.

## Responses

Return each response body as a `sealed record` named `<Name>Response`. Put
the record in the controller file or in `<Area>/<Name>Response.cs`. Put
several records of one entity in `<Area>/<Entity>Responses.cs`, for example
`Blocks/BlockRunResponses.cs`. The record is the list of the fields that go
out of the server. Thus, a new property of an entity stays inside until you
add it.

Do not return a type of a library project, such as a service record. Only
the XML docs of `EchoPhase.Server` go into the contract. Thus, a library
type has no descriptions there, and a change in the library changes the
contract without notice. The rule has two exceptions:

- A DTO of an external API that the server passes through (Discord,
  Twitch). It keeps the names of that API.
- A list or a map of simple values or response records, for example
  `Dictionary<string, Guid[]>`.

Map to the record with a static `From` method on the record. For a list,
use `.Select(XResponse.From)`. If a field depends on the user, write that
check in `From` (refer to `NoteResponse.From`). Then the access rule is in
one place.

Declare the record with `[ProducesResponseType<XResponse>(...)]`. Then the
contract contains the type, the `/// <param>` docs, and the nullability, and
the web client gets its types from the contract.

Do not return an entity or an anonymous object. The contract does not
contain such a body, so `openapi:check` cannot see its changes.
`ResponseTypeTests` fails if an action does not declare a typed success
response. A response without a body is 204. A redirect is 302. Use 202
without a body only for work that continues after the response. Then add
the action to `Untyped` in `ResponseTypeTests`, with the reason in a
comment. The test refuses other untyped success responses.

If a list loads large rows, you can also give the record a static
`Expression<Func<TEntity, XResponse>>` and use it in the query (`Select`).
Then the database sends only the columns of the response.

Permissions are `resource:action` constants (`Security.BitMasks/Constants`).
`RolePermissions.cs` gives them to roles. A new permission changes the
permission encoding in tokens. Tell this in the pull request.

## The API contract

The web client and other clients use the contract. The contract has two
files: `artifacts/openapi.json` for the REST API and `artifacts/asyncapi.json`
for the gateway. The registry keeps the two files in one artifact, because
the AsyncAPI document refers to `./openapi.json`. Nullability is important: a
reference type that is not nullable is a required field.

The contract must stay compatible with clients in a release series. Before
1.0, a series is a minor version (`0.2.x`). `mise run openapi:check` compares
the contract with the latest release of its series. It fails if it finds an
incompatible change.

The check compares the gateway with `asyncapi diff`. This comparison needs
Node.js. Without Node.js, the check skips the gateway and shows a note. The
GitHub workflows `Tests` and `Publish` always compare the gateway.
`openapi.err-ignore` applies only to the REST API.

If you must make an incompatible change, the commit must start a new series.
Before 1.0, this is a `feat!:` commit. For an intentional exception, add an
entry with its reason to `openapi.err-ignore`. The README tells about the two
methods in "Breaking API changes".

If more values can be added to an enum in the future, give it
`[ExtensibleEnum]`. Then a new value is a compatible change, and clients must
accept values that they do not know.
