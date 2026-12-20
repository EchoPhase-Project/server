# Workflow blocks and commands

This file tells how to add a workflow block and an admin command.

## A workflow block

1. Add a value to `BlockTypes` (`Runners/Blocks/BlockTypes.cs`).
2. Add the parameters in `Params/<X>Params.cs`. The class implements
   `IValidatable`. Each property has `[JsonPropertyName]`.
3. Add the handler in `Handlers/<X>Handler.cs`. The class derives from
   `BlockHandlerBase<XParams>` and has `[BlockType(...)]` with its
   description.

Handlers register automatically. A test fails if a block type does not have a
handler.

## A command

Commands are Spectre.Console `AsyncCommand<TSettings>` classes in
`Cli/Commands/<Area>/`. Register each command in
`Server/Extensions/HostExtensions.cs` with a description and examples. A test
validates the examples.

- A command returns `CliExit.Success` or `CliExit.Failure` (exit code 1).
- A command writes its output to stdout and its logs to stderr. Then users
  can send the output to other programs. Keep this behaviour.
- For a list, add the `--json` option.

All commands are in `EchoPhase.Cli`. Do not put a command in `Server`:
`CliCommandPlacementTests` fails. If a command needs a service that only
`Server` has, define an interface in `Cli/Commands/<Area>/` with only the
operations that the command uses. Implement the interface in `Server` and
register it in `Startup.cs`. `IWorkflowEditor` and `WorkflowEditor` show this
pattern.

### A command that changes data

If a command changes data, call the same service as the API. Do not write to
the database directly. Do not call `UserManager` directly. Then the audit,
the data change events, and the session revocation are the same for the
webapp, the CLI, and other clients.

The services do not examine permissions: the controllers do. The CLI is a
tool for the administrator of the server, so it has all permissions.

Some maintenance commands must work when the API does not run, or they have
no action in the API. Only these commands can change the data directly:
`migrate`, `prune`, `storage put`, and `storage rm`. The `storage` commands
change one object by its key, and the file records stay as they are. Write
the reason in a comment in the command.

A CLI client in a separate binary will use only the API, with a token. Thus,
it can do only the actions that the API permits for that token. Do not give
the client a path around the API. Such a path also skips the permission
checks.
