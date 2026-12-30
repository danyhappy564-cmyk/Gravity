using System.Text.Json.Nodes;
using Gravity.Spawn;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace Gravity.Core;

/// <summary>
/// SPTushonka Season Backport(1.4 시즌 백포트)가 더하는 맵 하나(End of the Line)와 봇 역할 셋(포보디르·부하·환영).
/// 그 모드가 없으면 여기 것은 하나도 켜지지 않는다: 게임이 모르는 역할 이름은 레이드 자료를 읽다가 오류가 난다.
/// 설정 파일을 읽기 전에 한 번 확인한다(GravityBoot).
/// </summary>
public static class SeasonBackport
{
    /// <summary>폴더 이름은 판마다 바뀔 수 있어 모드가 스스로 밝히는 id로 본다.</summary>
    public const string Guid = "com.sptushonka.seasonbackport.server";
    public const string MapId = "end_of_line", BossId = "povadyr";
    public const string BossRole = "bossPovadyr", GuardRole = "followerPovadyr", PhantomRole = "followerPovadyrPhantom";
    public static readonly string[] GearIds = ["boss_povadyr", "f_povadyr", "f_povadyr_phantom"];

    /// <summary>
    /// 이 빌드가 새 맵·새 보스를 다루는지. 처음 값은 다루지 않음(다루려면 -p:SeasonBackport=on). 다루지 않으면 그 모드가 있어도 새 맵과 보스는 화면에 없고 Gravity가 손대지 않는다.
    /// 원래 있던 맵을 망치지 않게 하는 것(지점이 바뀐 맵 알아보기, 클라의 시작 보스 부하)은 두 빌드 모두에 남는다.
    /// </summary>
#if NO_SEASON_BACKPORT
    public const bool Supported = false;
#else
    public const bool Supported = true;
#endif
    /// <summary>그 모드가 깔려 있는지.</summary>
    public static bool Present { get; private set; }
    /// <summary>깔려 있고 이 빌드가 다루는지: 새 맵·새 보스를 목록에 더한다.</summary>
    public static bool Installed { get; private set; }
    /// <summary>이 빌드가 아무것도 바꾸지 않을 맵인지(적대 관계처럼 맵을 가리지 않고 도는 것까지 쉰다).</summary>
    public static bool LeftAlone(string? map) => !Supported && string.Equals(map, MapId, StringComparison.OrdinalIgnoreCase);
    private static string? _data;

    public static void Detect(IEnumerable<SptMod> mods)
    {
        var mod = mods.FirstOrDefault(m => string.Equals(m.ModMetadata.ModGuid, Guid, StringComparison.OrdinalIgnoreCase));
        Present = mod != null;
        Installed = Present && Supported;
        _data = mod == null ? null : Path.Combine(mod.Directory, "SPT_Data");
        if (Installed) FactionHostility.AddSeasonBosses();
    }

    /// <summary>
    /// 모드가 없을 때 저장하면 화면에 없는 새 맵·새 보스 값이 빠질 수 있다(프리셋 적용, 처음 값으로). 다시 깔았을 때 그대로 쓰도록
    /// 전에 저장된 값을 남긴다. 화면이 보낸 칸은 건드리지 않고, 화면이 없앤 묶음(세트 등)을 되살리지도 않는다.
    /// </summary>
    public static void KeepHidden(JsonObject? before, JsonObject state)
    {
        if (Installed || before == null) return;
        foreach (var (key, old) in before)
        {
            if (key is MapId or BossId || GearIds.Contains(key)) { if (!state.ContainsKey(key)) state[key] = old?.DeepClone(); }
            else if (old is JsonObject o && state[key] is JsonObject s) KeepHidden(o, s);
        }
    }

    /// <summary>
    /// 다른 모드가 손대기 전의 맵 자료(base.json 글): SPT 원본에 이 모드가 바꾸는 스폰 지점을 반영한 것, 새 맵은 이 모드의 파일.
    /// 그냥 SPT 원본과 비교하면 이 모드가 지점을 더하고 뺀 맵(세관·연구소 등)을 다른 배치로 바뀐 맵으로 잘못 본다.
    /// 이 모드의 파일을 못 읽으면 SPT 원본 그대로.
    /// </summary>
    public static string? ShippedBase(string? sptData, string id)
    {
        if (sptData == null) return null;
        if (id == MapId) return Own(id);
        var file = BaseFile(sptData, id);
        if (!File.Exists(file)) return null;
        var raw = File.ReadAllText(file);
        if (Own(id) is not { } change) return raw;
        try { return WithSpawnPoints(raw, change); }
        catch { return raw; }
    }

    private static string BaseFile(string data, string id) => Path.Combine(data, "database", "locations", id, "base.json");

    private static string? Own(string id)
    {
        if (_data == null) return null;
        try { return File.ReadAllText(BaseFile(_data, id)); }
        catch { return null; }
    }

    /// <summary>모드의 LocationsLoader와 같은 규칙: AddedSpawnPointParams는 더하고, SpawnPointParams는 id로 찾아 적힌 칸만 바꾸며 Categories가 빈 목록이면 뺀다.</summary>
    private static string WithSpawnPoints(string raw, string change)
    {
        var c = JsonNode.Parse(change);
        var added = c?["AddedSpawnPointParams"] as JsonArray ?? [];
        var changed = c?["SpawnPointParams"] as JsonArray ?? [];
        if (added.Count == 0 && changed.Count == 0) return raw;
        var root = JsonNode.Parse(raw)!;
        var points = (JsonArray)root["SpawnPointParams"]!;
        foreach (var p in added) points.Add(p!.DeepClone());
        foreach (var p in changed.OfType<JsonObject>())
        {
            var id = p["Id"]!.GetValue<string>();
            if (points.FirstOrDefault(x => x?["Id"]?.GetValue<string>() == id) is not JsonObject known) continue;
            if (p["Categories"] is JsonArray { Count: 0 }) { points.Remove(known); continue; }
            foreach (var key in new[] { "Position", "Rotation", "Categories" })
                if (p[key] is { } v) known[key] = v.DeepClone();
        }
        return root.ToJsonString();
    }
}
