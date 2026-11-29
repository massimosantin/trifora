using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>The tooltip on the name of a file that probably holds secrets, shown in its colour.</summary>
/// <remarks>As the secret part of Bifora's <c>PanelViewController.swift</c> (the cell of the name).</remarks>
public sealed partial class FileListControl
{
    /// <summary>Why a name is in the colour of secrets; null for other names, and when the protection is off.</summary>
    internal string? SecretToolTip(FileItem item) =>
        !item.IsParentEntry && !item.IsDirectory && Palette.MarksSecrets && _panel?.IsMarked(item) != true
        && SecretNames.Kind(item.Name) is { } kind
            ? L("Probabilmente contiene segreti: %@", kind)
            : null;
}
