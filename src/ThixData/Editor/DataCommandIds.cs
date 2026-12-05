namespace ThixData.Editor;

/// <summary>The ids of ThixData's commands (<c>data.&lt;name&gt;</c>; entries of a menu <c>data.&lt;menu&gt;.&lt;entry&gt;</c>).</summary>
public static class DataCommandIds
{
    public const string View = "data.view";
    public const string ViewDatasheet = "data.view.datasheet";
    public const string ViewDesign = "data.view.design";
    public const string ViewSql = "data.view.sql";

    public const string Cut = "data.cut";
    public const string Copy = "data.copy";
    public const string Paste = "data.paste";

    public const string SortAscending = "data.sortAscending";
    public const string SortDescending = "data.sortDescending";
    public const string SortClear = "data.sortClear";
    public const string FilterSelection = "data.filterSelection";
    public const string FilterSelectionNot = "data.filterSelectionNot";
    public const string FilterColumn = "data.filterColumn";
    public const string FilterToggle = "data.filterToggle";
    public const string FilterClear = "data.filterClear";

    public const string Refresh = "data.refresh";
    public const string NewRecord = "data.newRecord";
    public const string SaveRecord = "data.saveRecord";
    public const string DeleteRecord = "data.deleteRecord";
    public const string SelectAll = "data.selectAll";
    public const string Find = "data.find";
    public const string Replace = "data.replace";

    public const string CreateTable = "data.createTable";
    public const string CreateTableDesign = "data.createTableDesign";
    public const string CreateQuery = "data.createQuery";

    public const string ImportCsv = "data.importCsv";
    public const string ExportCsv = "data.exportCsv";

    public const string Relationships = "data.relationships";
    public const string NavigationPane = "data.navigationPane";

    public const string NavigationOpen = "data.nav.open";
    public const string NavigationDesign = "data.nav.design";
    public const string NavigationRename = "data.nav.rename";
    public const string NavigationDelete = "data.nav.delete";

    public const string AddTextField = "data.field.addText";
    public const string AddNumberField = "data.field.addNumber";
    public const string AddCurrencyField = "data.field.addCurrency";
    public const string AddDateField = "data.field.addDate";
    public const string AddYesNoField = "data.field.addYesNo";
    public const string AddLongTextField = "data.field.addLongText";
    public const string DeleteField = "data.field.delete";
    public const string RenameField = "data.field.rename";
    public const string FieldRequired = "data.field.required";
    public const string FieldUnique = "data.field.unique";

    public const string PrimaryKey = "data.design.primaryKey";
    public const string InsertRows = "data.design.insertRows";
    public const string DeleteRows = "data.design.deleteRows";

    public const string RunQuery = "data.query.run";

    public const string AddRelationship = "data.rel.add";
    public const string EditRelationship = "data.rel.edit";
    public const string DeleteRelationship = "data.rel.delete";
}
