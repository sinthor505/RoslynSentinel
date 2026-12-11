namespace RoslynSentinel.Engines.Basic;

internal static class ChangeSignatureMessages
{
    internal static string MetadataMember(string member)
    {
        return $"'{member}' belongs to this method's hierarchy and has no editable source declaration (it comes from a referenced " +
            "assembly or is generated), so the parameter list cannot be changed across the whole hierarchy. Nothing was changed.";
    }

    internal static string MethodGroupInHierarchy(string site)
    {
        throw new NotImplementedException(); // TODO: implement (Step 7)
    }

    internal static string WrapperAcrossDeclarations(string member)
    {
        throw new NotImplementedException(); // TODO: implement (Step 7)
    }

    // Temporary refusal text.
    internal static string NamesOrDefaultsDiffer(string member)
    {
        throw new NotImplementedException(); // TODO: implement (Step 7)
    }
}
