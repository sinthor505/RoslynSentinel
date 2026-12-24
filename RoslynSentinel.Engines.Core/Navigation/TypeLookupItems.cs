using RoslynSentinel.Common.Resolution;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>
/// What a lookup of a type by name found for that type, with the automatic type pick behind it (null when there was none).
/// In-process only: services unwrap <see cref="Items"/>.
/// </summary>
public sealed record TypeLookupItems<TItem>(IReadOnlyList<TItem> Items, SelectionFact? Selection) : IOperationSuccess;
