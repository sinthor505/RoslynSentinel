namespace RoslynSentinel.Engines.RoslynFeatures;

public sealed record ExtractInterfaceRequest(string InterfaceName, string FileName, IReadOnlyList<string> MemberNames);
