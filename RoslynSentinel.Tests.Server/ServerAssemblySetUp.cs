// Global namespace on purpose - a SetUpFixture in a namespace only covers that namespace.

// ToolCallHint builds its fallback tool catalog once per process from the assemblies loaded at that moment (it
// force-loads only Tools.*). The server-control tools are declared in Server.Advanced, so without this a test that
// builds the catalog before any server type is used would make hint fixtures that expect a call to one of those tools
// render a bare name, depending on test order.
// The server installs ToolSurfaceHooks at registration, which sets that catalog factory. A test run that never loads the
// server installs nothing, so this one-time setup installs it for every fixture. ToolSurfaceHookDefaultsTests unsets the
// hook and restores it itself, so it is not affected.
[SetUpFixture]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1050:Declare types in namespaces", Justification = "Global namespace on purpose: covers the whole assembly.")]
public sealed class ServerAssemblySetUp
{
    [OneTimeSetUp]
    public void LoadServerAssembly()
    {
        // Keeps in-process test hosts from writing call transcripts into the real-session folder.
        RoslynSentinel.Server.Advanced.Delivery.ToolCallTranscript.UseTestHostDefaults();
        _ = typeof(RoslynSentinel.Server.Advanced.DeclaredToolCatalog).Assembly;
        // Hint fixtures expect the server-control tool names in the fallback catalog; set the factory for every fixture.
        RoslynSentinel.Server.Advanced.ToolSurfaceHooks.Install();
    }
}
