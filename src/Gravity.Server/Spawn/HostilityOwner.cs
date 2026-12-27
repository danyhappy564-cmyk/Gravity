using System.Reflection;
using System.Text.RegularExpressions;

namespace Gravity.Spawn;

/// <summary>
/// 2.0.7: 봇끼리의 적대 관계를 누가 정하나(사용자 12-28 "SAIN을 쓰면 Gravity가 정한 관계는 자동으로 꺼지게").
/// "gravity" = Gravity, "zzap" = 같은 설정 화면을 가진 SAIN zzap(늘 SAIN), "sain" = 관계를 스스로 정하는 원작 SAIN 5.0.0-rc4 이상(고르면 Gravity가 나머지를 정함).
/// </summary>
public static class HostilityOwner
{
    public const string Gravity = "gravity", Zzap = "zzap", Sain = "sain";
    /// <summary>서버를 켤 때 한 번 정한다.</summary>
    public static string Current { get; internal set; } = Gravity;

    public static string Detect(IEnumerable<Assembly> loaded)
    {
        string? version = null;
        foreach (var a in loaded)
        {
            var name = a.GetName().Name;
            if (name == "SAINServerMod" && a.GetType("SAINServerMod.Hostility.FactionHostility") != null) return Zzap;
            if (name == "SAIN.Preset.Shared")
                version = a.GetType("SAIN.Preset.Shared.SAINVersionInfo")?.GetField("SAINFullVersion", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string;
        }
        return SetsRelations(version) ? Sain : Gravity;
    }

    /// <summary>5.0.0-rc4부터 원작 SAIN이 PMC·스캐브·컬티스트·스커지의 관계를 스스로 정한다.</summary>
    internal static bool SetsRelations(string? version)
    {
        var m = Regex.Match(version ?? "", @"^(\d+)\.(\d+)\.(\d+)(?:-rc\.?(\d+))?");
        if (!m.Success) return false;
        var major = int.Parse(m.Groups[1].Value);
        if (major != 5) return major > 5;
        return m.Groups[2].Value != "0" || m.Groups[3].Value != "0" || !m.Groups[4].Success || int.Parse(m.Groups[4].Value) >= 4;
    }
}
