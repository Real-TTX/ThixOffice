namespace ThixData.Core.Model;

/// <summary>
/// How a field stores its values – Access's data types, with the field sizes of "Zahl" as types of their own. An AutoWert is a
/// <see cref="Long"/> (or <see cref="ReplicationId"/>) with <see cref="FieldSchema.IsAutoNumber"/>, a calculated field has the type of its
/// result and an <see cref="FieldSchema.Expression"/>.
/// </summary>
public enum FieldType
{
    /// <summary>Kurzer Text (up to 255 characters).</summary>
    ShortText,

    /// <summary>Langer Text (Memo).</summary>
    LongText,

    /// <summary>Zahl › Byte (0–255).</summary>
    Byte,

    /// <summary>Zahl › Integer (16 bit).</summary>
    Integer,

    /// <summary>Zahl › Long Integer (32 bit); also the AutoWert.</summary>
    Long,

    /// <summary>Großzahl (64 bit).</summary>
    BigInt,

    /// <summary>Zahl › Single.</summary>
    Single,

    /// <summary>Zahl › Double.</summary>
    Double,

    /// <summary>Zahl › Dezimal (precision and scale).</summary>
    Decimal,

    /// <summary>Zahl › Replikations-ID (a GUID).</summary>
    ReplicationId,

    /// <summary>Währung (four decimal places, exact).</summary>
    Currency,

    /// <summary>Datum/Uhrzeit.</summary>
    DateTime,

    /// <summary>Ja/Nein.</summary>
    YesNo,

    /// <summary>OLE-Objekt (bytes).</summary>
    OleObject,

    /// <summary>Link (a text Access shows as a link).</summary>
    Hyperlink,

    /// <summary>Anlage (files in a hidden table of the Access file; shown, kept, not changed here).</summary>
    Attachment,

    /// <summary>Bytes of a type ThixData does not know (kept as they are, never changed).</summary>
    Binary,
}

/// <summary>The size of an index entry: Access's "Indiziert" property of a field.</summary>
public enum FieldIndexing
{
    /// <summary>Nein.</summary>
    None,

    /// <summary>Ja (Duplikate möglich).</summary>
    Duplicates,

    /// <summary>Ja (Ohne Duplikate).</summary>
    Unique,
}

/// <summary>German names and properties of the field types (the Entwurfsansicht, the status bar, validation).</summary>
public static class FieldTypes
{
    private static readonly string[] GermanDataTypes =
    [
        "AutoWert", "Kurzer Text", "Langer Text", "Zahl", "Großzahl", "Datum/Uhrzeit", "Währung", "Ja/Nein", "OLE-Objekt", "Link", "Anlage", "Berechnet",
    ];

    private static readonly string[] EnglishDataTypes =
    [
        "AutoNumber", "Short Text", "Long Text", "Number", "Large Number", "Date/Time", "Currency", "Yes/No", "OLE Object", "Hyperlink", "Attachment", "Calculated",
    ];

    private static readonly string[] GermanNumberSizes = ["Byte", "Integer", "Long Integer", "Single", "Double", "Replikations-ID", "Dezimal"];

    private static readonly string[] EnglishNumberSizes = ["Byte", "Integer", "Long Integer", "Single", "Double", "Replication ID", "Decimal"];

    /// <summary>The choices of the column "Felddatentyp", in Access's order (in the language in force).</summary>
    public static IReadOnlyList<string> DataTypeChoices => IsGerman ? GermanDataTypes : EnglishDataTypes;

    /// <summary>The choices of "Feldgröße" for a Zahl (in the language in force).</summary>
    public static IReadOnlyList<string> NumberSizeChoices => IsGerman ? GermanNumberSizes : EnglishNumberSizes;

    /// <summary>The German choice for a choice in either language (the switches below compare German names).</summary>
    private static string German(string choice, string[] german, string[] english)
    {
        var index = Array.IndexOf(english, choice);
        return index >= 0 && Array.IndexOf(german, choice) < 0 ? german[index] : choice;
    }

    /// <summary>The name of the column "Felddatentyp" for <paramref name="field"/>.</summary>
    public static string DataTypeName(FieldSchema field)
    {
        if (field.IsAutoNumber)
        {
            return T("AutoWert", "AutoNumber");
        }

        if (field.Expression is not null)
        {
            return T("Berechnet", "Calculated");
        }

        return field.Type switch
        {
            FieldType.ShortText => T("Kurzer Text", "Short Text"),
            FieldType.LongText => T("Langer Text", "Long Text"),
            FieldType.Byte or FieldType.Integer or FieldType.Long or FieldType.Single or FieldType.Double or FieldType.Decimal or FieldType.ReplicationId => T("Zahl", "Number"),
            FieldType.BigInt => T("Großzahl", "Large Number"),
            FieldType.Currency => T("Währung", "Currency"),
            FieldType.DateTime => T("Datum/Uhrzeit", "Date/Time"),
            FieldType.YesNo => T("Ja/Nein", "Yes/No"),
            FieldType.OleObject => T("OLE-Objekt", "OLE Object"),
            FieldType.Hyperlink => T("Link", "Hyperlink"),
            FieldType.Attachment => T("Anlage", "Attachment"),
            _ => T("Binär", "Binary"),
        };
    }

    /// <summary>"Feldgröße" of a Zahl (null for other types).</summary>
    public static string? NumberSizeName(FieldType type) => type switch
    {
        FieldType.Byte => "Byte",
        FieldType.Integer => "Integer",
        FieldType.Long => "Long Integer",
        FieldType.Single => "Single",
        FieldType.Double => "Double",
        FieldType.ReplicationId => T("Replikations-ID", "Replication ID"),
        FieldType.Decimal => T("Dezimal", "Decimal"),
        _ => null,
    };

    /// <summary>The type of a choice of "Felddatentyp" in either language (a Zahl is a Long Integer, like a new number field in Access).</summary>
    public static FieldType TypeOfChoice(string choice) => German(choice, GermanDataTypes, EnglishDataTypes) switch
    {
        "AutoWert" => FieldType.Long,
        "Kurzer Text" => FieldType.ShortText,
        "Langer Text" => FieldType.LongText,
        "Zahl" => FieldType.Long,
        "Großzahl" => FieldType.BigInt,
        "Datum/Uhrzeit" => FieldType.DateTime,
        "Währung" => FieldType.Currency,
        "Ja/Nein" => FieldType.YesNo,
        "OLE-Objekt" => FieldType.OleObject,
        "Link" => FieldType.Hyperlink,
        "Anlage" => FieldType.Attachment,
        "Berechnet" => FieldType.Double,
        _ => FieldType.ShortText,
    };

    /// <summary>The type of a choice of "Feldgröße" in either language.</summary>
    public static FieldType TypeOfNumberSize(string choice) => German(choice, GermanNumberSizes, EnglishNumberSizes) switch
    {
        "Byte" => FieldType.Byte,
        "Integer" => FieldType.Integer,
        "Single" => FieldType.Single,
        "Double" => FieldType.Double,
        "Replikations-ID" => FieldType.ReplicationId,
        "Dezimal" => FieldType.Decimal,
        _ => FieldType.Long,
    };

    /// <summary>True for the types of numbers (aligned right, summed by "Summen").</summary>
    public static bool IsNumeric(FieldType type) =>
        type is FieldType.Byte or FieldType.Integer or FieldType.Long or FieldType.BigInt or FieldType.Single or FieldType.Double or FieldType.Decimal
            or FieldType.Currency;

    /// <summary>True for the types whose values are text.</summary>
    public static bool IsText(FieldType type) => type is FieldType.ShortText or FieldType.LongText or FieldType.Hyperlink;

    /// <summary>True for the types the datasheet cannot change (bytes, attachments).</summary>
    public static bool IsReadOnlyInDatasheet(FieldType type) => type is FieldType.OleObject or FieldType.Attachment or FieldType.Binary;
}
