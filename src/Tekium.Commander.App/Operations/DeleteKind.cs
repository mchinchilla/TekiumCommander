namespace Tekium.Commander.App.Operations;

/// <summary>Which delete confirmation to show. Permanent and NoTrash are the strong one, Cancel by default.</summary>
internal enum DeleteKind
{
    /// <summary>F8: to the trash, undoable.</summary>
    Trash,

    /// <summary>Shift+F8: permanent.</summary>
    Permanent,

    /// <summary>After F8, for entries whose location has no trash: permanent, offered instead.</summary>
    NoTrash,
}
