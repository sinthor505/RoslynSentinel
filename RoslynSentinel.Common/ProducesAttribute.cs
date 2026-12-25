namespace RoslynSentinel.Common;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Parameter | AttributeTargets.Property, AllowMultiple = true)]
public sealed class ProducesAttribute : Attribute
{
    public DataTag Tag
    {
        get;
    }

    public bool Required
    {
        get;
    }

    public ProducesAttribute(DataTag tag, bool required = false)
    {
        this.Tag = tag;
        this.Required = required;
    }
}
