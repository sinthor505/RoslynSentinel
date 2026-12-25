namespace RoslynSentinel.Common.Paging;

/// <summary>The kind of pageable sequence a result envelope has (<see cref="SequenceDescriptor.Kind"/>).</summary>
// TODO: interim in Common (large-result store): Common SequenceDescriptor has it as a member
public enum SequenceKind
{
    /// <summary>No sequence: the caller keeps using <c>ResultPager.Fit</c> (dictionaries, nested shapes, scalar-only data).</summary>
    None,

    /// <summary>One or more arrays; a unit is one array element.</summary>
    Lists,

    /// <summary>One large string; a unit is one line (or one chunk of an overlong line).</summary>
    Lines,
}
