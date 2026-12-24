using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>A fact: an edit was refused because its content exceeds the size limit of the tool that received it.</summary>
/// <param name="Shape">The shape of the rejected content.</param>
public sealed record OversizedEditHint(RejectedContentShape Shape) : IEngineHint;
