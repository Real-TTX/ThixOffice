using Avalonia.Controls;
using ThixData.Core.Editing;

namespace ThixData.Editor;

/// <summary>What an object of the navigation pane is.</summary>
public enum DataObjectKind
{
    Table,
    Query,
    Relationships,
    Other,
}

/// <summary>How an object is shown (Access's Ansichten).</summary>
public enum DataView
{
    Datasheet,
    Design,
    Sql,
    Relationships,
    Info,
}

/// <summary>An object open in a tab of the editor: a table's datasheet or design, a query's result or SQL, the relationships.</summary>
public interface IObjectView
{
    string ObjectName { get; }

    DataObjectKind Kind { get; }

    DataView View { get; }

    /// <summary>The name of the view for the status bar ("Datenblattansicht").</summary>
    string ViewName { get; }

    Control Control { get; }

    /// <summary>The view is left (another tab, another view, saving): pending input is stored; false when it was refused.</summary>
    bool Leave();

    /// <summary>The session changed.</summary>
    void Refresh(DataChange change);

    void FocusView();

    void ApplyZoom(double zoom);

    /// <summary>The object was renamed.</summary>
    void Renamed(string newName);
}
