using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>What a member read returns for a name when <c>preferredTarget</c> is omitted.</summary>
public enum MemberReadDefault
{
    /// <summary>A type over its own constructors only; any other same-named declaration is ambiguous.</summary>
    strict,

    /// <summary>The type over any same-named member, disclosed by a note.</summary>
    @class
}

/// <summary>
/// Startup switch for the member read of ReadFile(memberName) and Member(view): <c>--member-read-default</c> first, then the
/// <c>ROSLYNSENTINEL_MEMBER_READ_DEFAULT</c> environment variable. <c>strict</c> by default. Read-only after startup.
/// </summary>
[StartupSettingGroup("Member read default")]
public static class MemberReadDefaultOptions
{
    /// <summary>The startup setting backing <see cref="Value"/>.</summary>
    public static readonly StartupSetting<MemberReadDefault> Setting = StartupSetting.Enum<MemberReadDefault>("--member-read-default", "ROSLYNSENTINEL_MEMBER_READ_DEFAULT", MemberReadDefault.strict, "What a member read returns when preferredTarget is omitted: strict, or class (the type over any same-named member).", SettingScope.Server);

    /// <summary>The configured default.</summary>
    public static MemberReadDefault Value => Setting.Value;

    /// <summary>Populates the settings from args and environment. Call once at process startup, before DI is built.</summary>
    public static void Configure(string[] args)
    {
        StartupSettings.ConfigureGroup(typeof(MemberReadDefaultOptions), args);
    }

    /// <summary>The <c>preferredTarget</c> a read passes on: the caller's value, else the one the setting stands for.</summary>
    public static PreferredTarget? Apply(PreferredTarget? requested)
        => requested ?? (Value == MemberReadDefault.@class ? PreferredTarget.@class : null);
}
