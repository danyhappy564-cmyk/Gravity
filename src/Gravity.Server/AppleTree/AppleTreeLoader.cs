using System.Reflection;
using Gravity.Web;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;

namespace Gravity.AppleTree;

/// <summary>
/// 서버가 켜질 때 한 번: AppleTree 화면의 자료를 채우고 관리 페이지 탭으로 올린다.
/// Gravity 자료가 준비된 뒤여야 하므로 순서는 GravityLoader(PostLoad + 1)보다 늦게.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 2)]
public class AppleTreeLoader(ISptLogger<AppleTreeLoader> logger, ModHelper modHelper, SaveServer saves, TemplateTable templates,
    SPTarkov.Server.Core.Helpers.Items.PresetHelper presets, SPTarkov.Server.Core.Models.Spt.Tables.GlobalTable globals) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var root = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
            // 사용자 파일(사진 설정·조끼 배치·실패 기록)은 Gravity 설정 폴더 아래 한 칸에
            var config = Path.Combine(root, "config", AppleTreeInfo.Id);
            var www = Path.Combine(root, "wwwroot", AppleTreeInfo.Id);
            AppleTreeApi.Saves = saves;
            AppleTreeApi.ClothingSource = ClothingCache(templates);
            AppleTreeApi.ClothLevelSource = ClothLevel;
            AppleTreeApi.TemplatesSource = TemplateCache(templates);
            AppleTreeApi.BriefSource = BriefOf(templates);
            AppleTreeApi.PresetSource = PresetCache(presets);
            // 과적 기준(무게 막대): 전역 표 Stamina.BaseOverweightLimits — 다른 모드가 바꾼 값까지 부를 때마다 읽음
            AppleTreeApi.LimitsSource = () => { var v = globals.Configuration?.Stamina?.BaseOverweightLimits; return v is not { } w ? null : ((double)w.X, (double)w.Y); };
            // 조끼 격자 화면 배치: 클라가 재서 config/appletree/layouts.json에
            var tc = AppleTreeApi.TemplatesSource;
            LayoutStore.Current = new LayoutStore(Path.Combine(config, "layouts.json"), () => tc()?.LayoutNames() ?? new Dictionary<string, (int H, int V)[]>());
            AppleTreeApi.LayoutSource = tpl => LayoutStore.Current?.For(tc()?.Get(tpl));
            // 사진: wwwroot/appletree/icons/<해시>.jpg|png (/gravity/addon/appletree/icons/… 로 내줌), 설정은 config/appletree/appletree.json
            // 내장 방탄 조각(BuiltInInserts)은 게임이 사진을 그리지 못함(12-15 측정 31/31 시간 초과) → 할 일에 넣지 않음
            IconStore.Current = new IconStore(Path.Combine(www, "icons"), Path.Combine(config, "appletree.json"),
                hidden: tpl => tc()?.IsA(tpl, "65649eb40bf0ed77b8044453") == true,
                // 조립 사진이 없을 때: 총은 몸통만 말고 게임 기본 조립품 사진(8차)
                preset: tpl => AppleTreeApi.PresetSource?.Invoke(tpl) is { Count: > 0 } p
                    ? new System.Text.Json.Nodes.JsonArray(p.Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                        { ["_id"] = i.Id, ["_tpl"] = i.Tpl, ["parentId"] = i.ParentId, ["slotId"] = i.SlotId }).ToArray())
                    : null);
            // 다른 모드의 세트 묶음: 부를 때마다 폴더를 다시 읽음(작은 파일, 탭을 열 때만)
            var modsRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root));
            var self = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
            if (modsRoot != null) AppleTreeApi.PacksSource = () => SetPacks.Scan(modsRoot, self);
            GravityAddons.Register(AppleTreeAddon.Create(www));
            logger.Info($"{AppleTreeInfo.Tag} " + (AppleTreeInfo.On ? Gravity.L.T("켜짐", "on") : Gravity.L.T("꺼짐(관리 페이지 AppleTree 탭에서 켭니다)", "off (turn it on in the AppleTree tab of the Gravity page)")));
            if (modsRoot != null && Directory.Exists(Path.Combine(modsRoot, "GravityAppleTree")))
                logger.Warning($"{AppleTreeInfo.Tag} " + Gravity.L.T("따로 설치한 옛 GravityAppleTree 폴더가 있습니다. AppleTree는 이제 Gravity에 들어 있으니 서버와 BepInEx/plugins의 그 폴더를 지우십시오",
                    "found the old separate GravityAppleTree folder. AppleTree now ships inside Gravity; delete that folder from user/mods and BepInEx/plugins"));
            TagImportPatches.Log = m => logger.Info(m);
            TagImportPatches.Enable();
        }
        catch (Exception ex)
        {
            logger.Error($"{AppleTreeInfo.Tag} " + Gravity.L.T("시작 실패", "failed to start") + $": {ex.Message}");
        }
        return Task.CompletedTask;
    }

    /// <summary>게임 화면 격자 배치 이름: 조끼는 RigLayoutName, 가방 등은 GridLayoutName(게임 "UI/Rig Layouts/" + 이름). 없으면 null.</summary>
    private static string? LayoutName(SPTarkov.Server.Core.Models.Eft.Common.Tables.TemplateItemProperties? p)
    {
        var n = !string.IsNullOrWhiteSpace(p?.RigLayoutName) ? p.RigLayoutName : p?.GridLayoutName;
        return string.IsNullOrWhiteSpace(n) ? null : n.Trim();
    }

    /// <summary>부착물 자리·격자 자료: 처음 요청 때 한 번(모드 아이템이 다 들어온 뒤).</summary>
    private static Func<TemplateInfo?> TemplateCache(TemplateTable templates)
    {
        TemplateInfo? cache = null;
        return () => cache ??= Build();

        TemplateInfo? Build()
        {
            if (templates.Items is not { } items) return null;
            return new TemplateInfo(items.Values.Where(t => t is not null).Select(t => new TplNode(
                t.Id.ToString(), t.Parent.ToString(), string.Equals(t.Type, "Node", StringComparison.OrdinalIgnoreCase),
                (t.Properties?.Slots ?? []).Where(s => s?.Name is not null).Select(s => new TplSlot(s.Name!, s.Required == true,
                    (s.Properties?.Filters ?? []).SelectMany(f => f.Filter ?? []).Select(m => m.ToString()).ToArray())).ToArray(),
                (t.Properties?.Grids ?? []).Where(g => g is not null).Select(g => new TplGrid(g.Name ?? "", g.Properties?.CellsH ?? 0, g.Properties?.CellsV ?? 0,
                    (g.Properties?.Filters ?? []).SelectMany(f => f.Filter ?? []).Select(m => m.ToString()).ToArray(),
                    (g.Properties?.Filters ?? []).SelectMany(f => f.ExcludedFilter ?? []).Select(m => m.ToString()).ToArray())).ToArray(),
                t.Properties?.Width ?? 1, t.Properties?.Height ?? 1, LayoutName(t.Properties))
            {
                Ammo = (t.Properties?.Chambers ?? []).Concat(t.Properties?.Cartridges ?? []).Where(c => c is not null)
                    .SelectMany(c => c!.Properties?.Filters ?? []).SelectMany(f => f.Filter ?? []).Select(m => m.ToString()).Distinct().ToArray(),
                Conflicts = (t.Properties?.ConflictingItems ?? []).Select(m => m.ToString()).Distinct().ToArray()
            }));
        }
    }

    /// <summary>팝업 카드 정보: 이름은 Gravity 언어 자료(kr·en), 가격·출처는 Gravity 아이템 정보.</summary>
    private static Func<string, ItemBrief?> BriefOf(TemplateTable templates)
    {
        Dictionary<string, string>? ko = null, en = null;
        return id =>
        {
            if (templates.Items is not { } items || !MongoId.IsValidMongoId(id) || !items.TryGetValue(new MongoId(id), out var t) || t is null) return null;
            ko ??= Loc("kr") ?? Loc("ko");
            en ??= Loc("en");
            var e = Name(en, id) ?? t.Name ?? id;
            var info = Gravity.Gear.GearRuntime.Items.Info.GetValueOrDefault(id);
            return new ItemBrief(Name(ko, id) ?? e, e, t.Properties?.Width ?? 1, t.Properties?.Height ?? 1, info?.Price ?? 0, info?.Source ?? "vanilla",
                (int)Math.Min(1000, t.Properties?.Cartridges?.FirstOrDefault()?.MaxCount ?? 0),
                t.Properties?.Weight ?? 0, t.Properties?.Ergonomics ?? 0, t.Properties?.Recoil ?? 0, t.Properties?.PenetrationPower ?? 0, t.Properties?.Damage ?? 0,
                t.Properties?.ArmorClass ?? 0, t.Properties?.BlindnessProtection ?? 0,
                t.Properties?.RecoilForceUp ?? 0, t.Properties?.RecoilForceBack ?? 0, t.Properties?.CenterOfImpact ?? 0, t.Properties?.Accuracy ?? 0, t.Properties?.Velocity ?? 0, (int)(t.Properties?.BFirerate ?? 0),
                Armored(t) ? t.Properties?.ArmorMaterial?.ToString() : null, Armored(t) ? t.Properties?.MaxDurability ?? 0 : 0,
                Armored(t) ? (t.Properties?.ArmorColliders ?? []).Concat(t.Properties?.ArmorPlateColliders ?? []).Where(z => !string.IsNullOrWhiteSpace(z)).Distinct().ToArray() : null);
        };

        static bool Armored(SPTarkov.Server.Core.Models.Eft.Common.Tables.TemplateItem t) => (t.Properties?.ArmorClass ?? 0) > 0;

        static Dictionary<string, string>? Loc(string lang)
        {
            try { return Gravity.Gear.GearRuntime.Locale?.Invoke(lang) is { Count: > 0 } d ? d : null; }
            catch { return null; }
        }

        static string? Name(Dictionary<string, string>? d, string id) =>
            d != null && d.TryGetValue(id + " Name", out var n) && !string.IsNullOrWhiteSpace(n) ? n : null;
    }

    /// <summary>
    /// 게임 기본 프리셋(무기·장비) 트리, 뿌리 tpl로 찾음 — 처음 요청 때 한 번(모드 프리셋이 다 들어온 뒤).
    /// 뿌리의 parentId·slotId는 비운다(프리셋 원본엔 보관 위치가 붙기도 함). 같은 뿌리가 둘이면 앞의 것.
    /// </summary>
    private static Func<string, IReadOnlyList<PresetItem>?> PresetCache(SPTarkov.Server.Core.Helpers.Items.PresetHelper presets)
    {
        Dictionary<string, IReadOnlyList<PresetItem>>? cache = null;
        return tpl => (cache ??= Build()).GetValueOrDefault(tpl);

        Dictionary<string, IReadOnlyList<PresetItem>> Build()
        {
            var d = new Dictionary<string, IReadOnlyList<PresetItem>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var p in presets.GetDefaultWeaponPresets().Values.Concat(presets.GetDefaultEquipmentPresets().Values))
                {
                    if (p?.Items is not { Count: > 0 } items) continue;
                    var key = items[0].Template.ToString();
                    if (d.ContainsKey(key)) continue;
                    d[key] = items.Select((i, n) => new PresetItem(i.Id.ToString(), i.Template.ToString(), n == 0 ? null : i.ParentId, n == 0 ? null : i.SlotId)).ToList();
                }
            }
            catch { /* 프리셋 자료를 못 읽으면 프리셋 없이(필수 자리 채우기) */ }
            return d;
        }
    }

    /// <summary>옷 목록은 처음 요청 때 한 번 만든다(Gravity 언어 자료·모드 옷 출처가 준비된 뒤).</summary>
    // Gravity가 레이드 준비 때 만든 옷 레벨(래그맨 판매 레벨) + 모드 옷 규칙(level·price만 레벨이 있음)
    private static int ClothLevel(string id)
    {
        try
        {
            var it = Gravity.Gear.GearRuntime.Items;
            if (it.ClothingLevel.TryGetValue(id, out var lv)) return Math.Max(1, lv);
            return it.ModClothRules.TryGetValue(id, out var r) && r.Kind is "level" or "price" ? Math.Max(1, r.Level) : 0;
        }
        catch { return 0; }
    }

    private static Func<IReadOnlyList<ClothingEntry>> ClothingCache(TemplateTable templates)
    {
        IReadOnlyList<ClothingEntry>? cache = null;
        return () => cache ??= Build();

        IReadOnlyList<ClothingEntry> Build()
        {
            var table = templates.Customization ?? new();
            var custom = table.Select(kv =>
                (kv.Key.ToString(), kv.Value?.Properties?.BodyPart, (IEnumerable<string>?)kv.Value?.Properties?.Side, kv.Value?.Name ?? kv.Value?.Properties?.Name)).ToList(); // _name 먼저: wild_body_victory(Properties.Name은 wild_body뿐)
            var ko = Loc("kr") ?? Loc("ko"); // 게임 언어 코드는 kr(Gravity와 같음)
            var en = Loc("en");
            var src = Gravity.Gear.GearRuntime.Items.Clothing.ToDictionary(c => c.Id, c => c.Source, StringComparer.OrdinalIgnoreCase);
            // 5차 후기: 이름 열쇠가 없는 옷 → 그 옷을 묶는 상인 세트(Suite: _props.Body/Feet)의 이름
            var suites = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in table)
                foreach (var part in new[] { kv.Value?.Properties?.Body, kv.Value?.Properties?.Feet })
                    if (part is { } p && p.ToString() is { Length: > 0 } pid)
                        (suites.TryGetValue(pid, out var l) ? l : suites[pid] = []).Add(kv.Key.ToString());
            string? SuiteName(Dictionary<string, string>? d, string id) =>
                suites.TryGetValue(id, out var l) ? l.Select(s => Name(d, s)).FirstOrDefault(n => n != null) : null;
            return ClothingList.Build(custom, id => Name(ko, id), id => Name(en, id), src, id => SuiteName(ko, id), id => SuiteName(en, id));
        }

        static Dictionary<string, string>? Loc(string lang)
        {
            try { return Gravity.Gear.GearRuntime.Locale?.Invoke(lang) is { Count: > 0 } d ? d : null; }
            catch { return null; }
        }

        static string? Name(Dictionary<string, string>? d, string id) =>
            d != null && d.TryGetValue(id + " Name", out var n) && !string.IsNullOrWhiteSpace(n) ? n : null;
    }
}

/// <summary>관리 페이지 탭 정보(시험에서도 씀).</summary>
public static class AppleTreeAddon
{
    public static GravityAddon Create(string wwwroot) =>
        new(AppleTreeInfo.Id, "AppleTree", AppleTreeInfo.Version, wwwroot, "appletree.gjs", "appletree.css", AppleTreeApi.Handle, BuiltIn: true);
}
