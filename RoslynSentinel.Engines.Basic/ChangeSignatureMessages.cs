using RoslynSentinel.Services.Core.Hints;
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
        return $"Nothing was changed. Could not rewrite the reference at {site}; the old signature cannot be kept for it either, because " +
            "this change covers several declarations (overrides, base or interface members) and a wrapper covers only one. " +
            "Option: rewrite or remove that reference first.";
    }

    internal static string WrapperAcrossDeclarations(string member)
    {
        return $"oldSignature keepAsDeprecatedWrapper cannot wrap '{member}': this change covers several declarations (overrides, base or " +
            "interface members) and a wrapper covers only one. Nothing was changed. Option: " +
            $"{ToolCallHint.Call("ChangeSignature", ("oldSignature", "remove"))}.";
    }

    // Temporary refusal text.
    internal static string NamesOrDefaultsDiffer(string member)
    {
        return $"The declarations of '{member}' (overrides, base or interface members) differ in parameter names or default values, " +
            "so its parameter list cannot be changed across them. Nothing was changed. Option: give every declaration the same names and defaults first.";
    }
}
