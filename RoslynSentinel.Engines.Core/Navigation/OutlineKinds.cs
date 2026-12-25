using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>Single definition of the outline kind names shared by OutlineWalker, GetFileOutline and ListAll.</summary>
public static class OutlineKinds
{
    /// <summary>Kind name of a namespace declaration.</summary>
    public const string Namespace = "namespace";

    /// <summary>Kind name of a class declaration.</summary>
    public const string Class = "class";

    /// <summary>Kind name of an interface declaration.</summary>
    public const string Interface = "interface";

    /// <summary>Kind name of a struct declaration.</summary>
    public const string Struct = "struct";

    /// <summary>Kind name of a record declaration.</summary>
    public const string Record = "record";

    /// <summary>Kind name of an enum declaration.</summary>
    public const string Enum = "enum";

    /// <summary>Kind name of an enum member (rows are qualified Type.Member).</summary>
    public const string EnumMember = "enum member";

    /// <summary>Kind name of a method declaration.</summary>
    public const string Method = "method";

    /// <summary>Kind name of a property declaration.</summary>
    public const string Property = "property";

    /// <summary>Kind name of a constructor declaration.</summary>
    public const string Constructor = "constructor";

    /// <summary>Kind name of a field declaration.</summary>
    public const string Field = "field";

    /// <summary>Kind name of an event declaration (field-like or with accessors).</summary>
    public const string Event = "event";

    /// <summary>Kind name of an indexer declaration (row name is "this").</summary>
    public const string Indexer = "indexer";

    /// <summary>Kind name of a user-defined operator (row name is "operator +").</summary>
    public const string Operator = "operator";

    /// <summary>Kind name of a conversion operator (row name is "implicit operator T" or "explicit operator T").</summary>
    public const string Conversion = "conversion";

    /// <summary>Kind name of a destructor (row name is "~Type").</summary>
    public const string Destructor = "destructor";

    /// <summary>Kind name of a delegate declaration; deliberately not a type kind (see <see cref="IsTypeKind"/>), so a delegate row is a member of its enclosing type.</summary>
    public const string Delegate = "delegate";

    /// <summary>All outline kind names, in outline order.</summary>
    public static IReadOnlyList<string> All { get; } = new[]
    {
        Namespace, Class, Interface, Struct, Record, Enum, EnumMember, Method, Property, Constructor, Field,
        Event, Indexer, Operator, Conversion, Destructor, Delegate,
    };

    /// <summary>Maps a ListAll kind filter to the outline kind name; null means no kind filter.</summary>
    public static string? FromListAllKind(ListAllKind kind) => kind switch
    {
        ListAllKind.all => null,
        ListAllKind.enumMember => EnumMember,
        _ => kind.ToString(),
    };

    /// <summary>True for the kinds that declare a type (class, interface, struct, record, enum).</summary>
    public static bool IsTypeKind(string kind) =>
        kind is Class or Interface or Struct or Record or Enum;
}
