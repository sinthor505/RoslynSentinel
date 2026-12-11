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

    internal static string WrapperAcrossDeclarations(string member, string retryCall)
    {
        return $"oldSignature keepAsDeprecatedWrapper cannot wrap '{member}': this change covers several declarations (overrides, base or " +
            "interface members) and a wrapper covers only one. Nothing was changed. Option: " +
            $"{retryCall}.";
    }

    internal static string UnknownParameterIndex(string member, int originalIndex, int parameterCount)
    {
        return $"originalIndex {originalIndex} does not name a parameter of '{member}': it has {parameterCount} parameter(s), counted from 0. " +
            "Nothing was changed.";
    }

    internal static string RemovedParameterStillReferenced(string parameterName, string site)
    {
        return $"Cannot remove parameter '{parameterName}': it is still referenced at {site} (line in the changed text). Nothing was changed. " +
            "Option: remove that use first, or keep the parameter.";
    }
}
