// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Security.BitMasks.Constants;

namespace EchoPhase.Server.Realtime
{
    // Events for changes of the data: another tab, another device, or a
    // person an item is shared with loads it again. They carry the id (and
    // the stamp), never the item: each receiver reads it with its own
    // access. Sent by RealtimeDataChanges (IDataChangeEvents).

    /// <param name="Id">The item.</param>
    /// <param name="Stamp">Its concurrency stamp after the change; null when it has none, or when the change is beside it (a share), so load the item again. Equal to the stamp held: the change is known already.</param>
    public sealed record ItemChangedData(Guid Id, Guid? Stamp);

    /// <param name="Id">The item.</param>
    public sealed record ItemRemovedData(Guid Id);

    /// <summary>A note the user may read was created or changed: load it again.</summary>
    /// <param name="Note">Its id and stamp.</param>
    [RealtimeEvent(TypeName, Intents.Notes)]
    public sealed record NoteChangedEvent(ItemChangedData Note)
    {
        public const string TypeName = "note.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A note the user may read is gone for the user: deleted, or no longer shared with them.</summary>
    /// <param name="Note">Its id.</param>
    [RealtimeEvent(TypeName, Intents.Notes)]
    public sealed record NoteRemovedEvent(ItemRemovedData Note)
    {
        public const string TypeName = "note.removed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A package the user may read was created or changed: load it again.</summary>
    /// <param name="Package">Its id and stamp.</param>
    [RealtimeEvent(TypeName, Intents.Workflows)]
    public sealed record PackageChangedEvent(ItemChangedData Package)
    {
        public const string TypeName = "package.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A package the user may read is gone for the user: deleted, or no longer shared with them.</summary>
    /// <param name="Package">Its id.</param>
    [RealtimeEvent(TypeName, Intents.Workflows)]
    public sealed record PackageRemovedEvent(ItemRemovedData Package)
    {
        public const string TypeName = "package.removed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A workflow of a package the user may read was created or changed: load it again.</summary>
    /// <param name="Workflow">Its id and stamp.</param>
    [RealtimeEvent(TypeName, Intents.Workflows)]
    public sealed record WorkflowChangedEvent(ItemChangedData Workflow)
    {
        public const string TypeName = "workflow.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A workflow of a package the user may read is gone for the user: deleted, or no longer shared with them.</summary>
    /// <param name="Workflow">Its id.</param>
    [RealtimeEvent(TypeName, Intents.Workflows)]
    public sealed record WorkflowRemovedEvent(ItemRemovedData Workflow)
    {
        public const string TypeName = "workflow.removed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A file of the user's was created or changed: load it again.</summary>
    /// <param name="File">Its id and stamp.</param>
    [RealtimeEvent(TypeName, Intents.Files)]
    public sealed record FileChangedEvent(ItemChangedData File)
    {
        public const string TypeName = "file.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A file of the user's is gone for the user: deleted.</summary>
    /// <param name="File">Its id.</param>
    [RealtimeEvent(TypeName, Intents.Files)]
    public sealed record FileRemovedEvent(ItemRemovedData File)
    {
        public const string TypeName = "file.removed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A session of the user's was created or changed: load it again.</summary>
    /// <param name="Session">Its id and stamp.</param>
    [RealtimeEvent(TypeName, Intents.Login)]
    public sealed record SessionChangedEvent(ItemChangedData Session)
    {
        public const string TypeName = "session.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A session of the user's is gone for the user: deleted.</summary>
    /// <param name="Session">Its id.</param>
    [RealtimeEvent(TypeName, Intents.Login)]
    public sealed record SessionRemovedEvent(ItemRemovedData Session)
    {
        public const string TypeName = "session.removed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>An API client of the user's (never its secret) was created or changed: load it again.</summary>
    /// <param name="ApiClient">Its id and stamp.</param>
    [RealtimeEvent(TypeName, Intents.ApiClients)]
    public sealed record ApiClientChangedEvent(ItemChangedData ApiClient)
    {
        public const string TypeName = "api_client.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>An API client of the user's (never its secret) is gone for the user: deleted.</summary>
    /// <param name="ApiClient">Its id.</param>
    [RealtimeEvent(TypeName, Intents.ApiClients)]
    public sealed record ApiClientRemovedEvent(ItemRemovedData ApiClient)
    {
        public const string TypeName = "api_client.removed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A connection of the user's (never its tokens) was created or changed: load it again.</summary>
    /// <param name="Connection">Its id and stamp.</param>
    [RealtimeEvent(TypeName, Intents.Connections)]
    public sealed record ConnectionChangedEvent(ItemChangedData Connection)
    {
        public const string TypeName = "connection.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A connection of the user's (never its tokens) is gone for the user: deleted.</summary>
    /// <param name="Connection">Its id.</param>
    [RealtimeEvent(TypeName, Intents.Connections)]
    public sealed record ConnectionRemovedEvent(ItemRemovedData Connection)
    {
        public const string TypeName = "connection.removed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A notification of the user's was created or changed: load it again.</summary>
    /// <param name="Notification">Its id and stamp.</param>
    [RealtimeEvent(TypeName, Intents.Notifications)]
    public sealed record NotificationChangedEvent(ItemChangedData Notification)
    {
        public const string TypeName = "notification.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>A notification of the user's is gone for the user: deleted.</summary>
    /// <param name="Notification">Its id.</param>
    [RealtimeEvent(TypeName, Intents.Notifications)]
    public sealed record NotificationRemovedEvent(ItemRemovedData Notification)
    {
        public const string TypeName = "notification.removed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }

    /// <summary>The user's profile changed (name, user name, picture, time zone): load it again.</summary>
    /// <param name="User">The user's id; its stamp is always null.</param>
    [RealtimeEvent(TypeName, Intents.Account)]
    public sealed record UserChangedEvent(ItemChangedData User)
    {
        public const string TypeName = "user.changed";

        /// <summary>The event's type.</summary>
        public string Type => TypeName;
    }
}
