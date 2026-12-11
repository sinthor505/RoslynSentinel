namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// ChangeSignature's argument refusal texts that the service raises itself, defined once.
/// </summary>
internal static class ChangeSignatureToolMessages
{
    public static string InvalidName(int entry, int originalIndex, string name) =>
        $"parameters entry {entry} (0-based) has originalIndex {originalIndex} and name '{name}', which is not a valid C# identifier. Nothing was changed.";

    public static string WrapperOnRenameOnly(string methodName) =>
        $"oldSignature keepAsDeprecatedWrapper keeps the old signature beside the new one, and renaming parameters of '{methodName}' leaves the parameter types identical, so both cannot be declared. Nothing was changed. " +
        "oldSignature remove or auto renames without a wrapper.";
}
