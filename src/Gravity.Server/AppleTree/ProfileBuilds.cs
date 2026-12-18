using System.Text.Json;
using System.Text.Json.Nodes;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace Gravity.AppleTree;

/// <summary>SPT 프로필에 저장된 장비 빌드·무기 빌드를 읽는다(목록·가져오기·옷).</summary>
public static class ProfileBuilds
{
    /// <summary>[{id, name, equipment:[{id,name}], weapons:[{id,name}]}] — 빌드가 하나도 없는 프로필도 넣는다(화면이 "빌드 없음"을 보이게).</summary>
    public static JsonArray List(IReadOnlyDictionary<MongoId, SptProfile> profiles)
    {
        var arr = new JsonArray();
        foreach (var (id, p) in profiles.OrderBy(kv => kv.Value.ProfileInfo?.Username ?? "", StringComparer.Ordinal))
        {
            var b = p.UserBuildData;
            arr.Add(new JsonObject
            {
                ["id"] = id.ToString(),
                ["name"] = p.ProfileInfo?.Username ?? id.ToString(),
                ["equipment"] = Names(b?.EquipmentBuilds?.Select(x => (x.Id, x.Name))),
                ["weapons"] = Names(b?.WeaponBuilds?.Select(x => (x.Id, x.Name))),
            });
        }
        return arr;
    }

    /// <summary>빌드 하나를 세트로. 장비 빌드면 slot 무시, 무기 빌드면 slot(기본 FirstPrimaryWeapon). 없으면 null.</summary>
    public static JsonObject? Import(IReadOnlyDictionary<MongoId, SptProfile> profiles, string profileId, string buildId, string? slot)
    {
        if (!MongoId.IsValidMongoId(profileId) || !profiles.TryGetValue(new MongoId(profileId), out var p) || p.UserBuildData is not { } b) return null;
        if (b.EquipmentBuilds?.FirstOrDefault(x => x.Id.ToString() == buildId) is { } eq && eq.Items is { } ei)
            return BuildImport.FromEquipment(ToJson(ei), eq.Name ?? buildId, "build:" + buildId);
        if (b.WeaponBuilds?.FirstOrDefault(x => x.Id.ToString() == buildId) is { } wp && wp.Items is { } wi)
            return BuildImport.FromWeapon(ToJson(wi), wp.Name ?? buildId, slot ?? "FirstPrimaryWeapon", "build:" + buildId);
        return null;
    }

    /// <summary>프로필 PMC의 옷(상의·하의). 세트 옷 칸을 "내 캐릭터 옷"으로 채울 때.</summary>
    public static JsonObject? Clothes(IReadOnlyDictionary<MongoId, SptProfile> profiles, string profileId)
    {
        if (!MongoId.IsValidMongoId(profileId) || !profiles.TryGetValue(new MongoId(profileId), out var p)) return null;
        var c = p.CharacterData?.PmcData?.Customization;
        return new JsonObject { ["body"] = c?.Body?.ToString(), ["feet"] = c?.Feet?.ToString() };
    }

    private static JsonArray Names(IEnumerable<(MongoId Id, string? Name)>? builds)
    {
        var a = new JsonArray();
        if (builds != null) foreach (var (id, name) in builds) a.Add(new JsonObject { ["id"] = id.ToString(), ["name"] = name ?? id.ToString() });
        return a;
    }

    /// <summary>SPT 아이템 → JSON(_id·_tpl·parentId·slotId·location). SPT JsonUtil 설정(MongoId 등 변환기)을 쓴다 — 서버가 켜지면 JsonUtil이 만들어 둠.</summary>
    internal static JsonArray ToJson(IEnumerable<Item> items) =>
        JsonSerializer.SerializeToNode(items.ToList(), SPTarkov.Server.Core.Utils.JsonUtil.JsonSerializerOptionsNoIndent ?? JsonSerializerOptions.Default)?.AsArray() ?? [];
}
