using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gravity.Core;

namespace Gravity.Gear;

/// <summary>1.1.6 판정 한 줄의 제안: 아이템 id를 From 티어에서 To 티어로(둘 다 화면 티어 1~7).</summary>
public sealed record NeedFix(string Id, int From, int To);

/// <summary>
/// 1.1.6 판정 한 줄: 아이템(ItemId)이 그 티어(Tier, 1~7)에서 필요한 것을 못 쓴다.
/// Kind: scope(조준경 경로) · ammo(맞는 탄약) · required(필수 칸). Manual: 관련 아이템 중 직접 티어를 정한 것이 있음(화면 정렬용).
/// </summary>
public sealed record Need(string Kind, string ItemId, int Tier, string? Slot, IReadOnlyList<NeedFix> Suggest, string? Note, bool Manual)
{
    public string Key => Kind + "|" + ItemId + "|" + Slot + "|" + Tier;
    /// <summary>이 문제가 생기는 봇별 표 키(묶음 pmc·scavs… 또는 전용 표를 켠 봇 id). Gravity가 입히는 봇(장비 스위치 켬)만.</summary>
    public IReadOnlyList<string> Bots { get; init; } = [];
    /// <summary>봇별 표에 무게를 넣어 직접 넣은 아이템(자동 티어와 다른 티어에서 쓰일 수 있음).</summary>
    public bool Table { get; init; }
}

/// <summary>
/// 1.1.6 아이템 티어 점검. 봇 생성(GearApply)의 거르기 규칙 중 봇·판과 무관한 부분을 그대로 따라,
/// 총이 자기 티어에서 조준경·탄약·필수 칸 부품을 쓸 수 있는지 본다. 읽기만 한다.
/// </summary>
public static class GearNeeds
{
    private static readonly HashSet<string> PlateSlots = ["front_plate", "back_plate", "left_side_plate", "right_side_plate"];

    /// <summary>아이템의 티어(0~6): 직접 티어(1~7)가 있으면 그것, 없으면 자동 티어. 칸 키는 GearCatalog.Build와 같다.</summary>
    public static int Tier0(GearItems items, IReadOnlyDictionary<string, int> itemTier, string id, int partsShift = 0, bool inherit = false)
    {
        if (itemTier.TryGetValue(id, out var t) && t is >= 1 and <= 7) return t - 1;
        if (!items.Info.TryGetValue(id, out var i)) return 0;
        return GearItems.Shifted(items.TierOf(i.EquipmentSlots.FirstOrDefault() ?? i.Section + "/" + i.Slot, id, inherit), i, partsShift);
    }

    /// <summary>봇·판과 무관하게 막힌 아이템이 아닌지(전체 대상 블랙리스트·없는 아이템·퀘스트 템 막기·모드 꺼짐).</summary>
    public static bool Usable(GearSettings g, GearItems items, string id) => Usable(g, items, BlackAll(g), id);

    private static HashSet<string> BlackAll(GearSettings g) =>
        g.Blacklist.Where(e => e.Bots.Contains("all") && e.Tiers is null).Select(e => e.Id).ToHashSet(); // 티어 제한 항목은 BlackFor가 티어별로

    private static bool Usable(GearSettings g, GearItems items, HashSet<string> black, string id)
    {
        if (black.Contains(id)) return false;
        if (!items.Info.TryGetValue(id, out var info)) return true; // 자료 없는 아이템은 서버도 거르지 않는다
        if (!info.Available) return false;
        if (info.Quest && (g.NoQuest || g.BlockQuest)) return false;
        if (info.Mod && !g.ModsOn && !GearBelts.IsBelt(items, id)) return false;
        return !g.ModDisabled(info);
    }

    /// <summary>총 gunId가 티어 t(0~6)에서 조준경을 달 수 있는지. HasAny = 티어를 무시하면 경로가 있음, Ok = 티어 안 경로가 있음,
    /// Lift = 티어 위 고리 수가 가장 적은 경로에서 옮겨야 할 고리(같으면 티어 합 → 가격 합이 낮은 경로).</summary>
    internal static (bool HasAny, bool Ok, IReadOnlyList<string> Lift) ScopePath(GearSettings g, GearItems items,
        IReadOnlyDictionary<string, int> itemTier, string gunId, int t) => new Ctx(g, items, itemTier, BlackAll(g)).ScopePath(gunId, t);

    /// <summary>탐색 상한(GearCompatibility와 같은 값).</summary>
    private const int MaxDepth = 12, MaxVisit = 512;
    /// <summary>1.1.8 마운트 판정(거꾸로 따라가기)은 흔한 레일이 받는 부품이 많아 더 넓게 본다.</summary>
    private const int MaxVisitUp = 4096;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GearItems, Dictionary<string, List<string>>> Parents = new();

    /// <summary>호환 부품 표를 거꾸로 뒤집은 것: 부품 → 그 부품을 받는 아이템들(GearItems마다 한 번 만든다).</summary>
    private static Dictionary<string, List<string>> ParentsOf(GearItems items) => Parents.GetValue(items, it =>
    {
        var res = new Dictionary<string, List<string>>();
        foreach (var (parent, slots) in it.CompatibleMods.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            foreach (var list in slots.Values)
                foreach (var m in list)
                {
                    if (!res.TryGetValue(m, out var l)) res[m] = l = [];
                    if (!l.Contains(parent)) l.Add(parent);
                }
        return res;
    });

    /// <summary>티어 변경(change, 0 = 자동으로) 전후 판정 비교. Added = 바꾼 뒤에만 있는 문제, Fixed = 바꾸기 전에만 있던 문제.</summary>
    public static (IReadOnlyList<Need> Added, IReadOnlyList<Need> Fixed) Diff(GearSettings g, GearItems items,
        IReadOnlyDictionary<string, int> itemTier, IReadOnlyDictionary<string, int> change)
    {
        var after = new Dictionary<string, int>(itemTier);
        foreach (var (id, n) in change) { if (n is >= 1 and <= 7) after[id] = n; else after.Remove(id); }
        var before = Cached(g, items, itemTier);
        var now = Cached(g, items, after);
        var bk = before.Select(n => n.Key).ToHashSet();
        var ak = now.Select(n => n.Key).ToHashSet();
        // 1.1.8: 새로 생긴 줄끼리만 겹침을 뺀다(이미 있던 총 조준경 줄이 새 마운트 줄을 삼키면 묻기 창이 안 뜸 — 실서버 M21).
        return (Dedupe(now.Where(n => !bk.Contains(n.Key)).ToList(), _ => true), Dedupe(before.Where(n => !ak.Contains(n.Key)).ToList(), _ => true));
    }

    /// <summary>1.1.8: 최근 판정 4개(설정·아이템 자료 객체와 티어 맵이 같으면 다시 계산하지 않음). 연달아 바꿀 때 직전 '바꾼 뒤'가 다음 '바꾸기 전'이 된다.</summary>
    private static readonly List<(GearSettings G, GearItems I, string Sig, IReadOnlyList<Need> R)> Recent = [];

    private static IReadOnlyList<Need> Cached(GearSettings g, GearItems items, IReadOnlyDictionary<string, int> tiers)
    {
        var sig = string.Join(",", tiers.Where(kv => kv.Value is >= 1 and <= 7).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));
        lock (Recent)
            foreach (var r in Recent)
                if (ReferenceEquals(r.G, g) && ReferenceEquals(r.I, items) && r.Sig == sig) return r.R;
        var res = Check(g, items, tiers, false);
        lock (Recent) { Recent.Add((g, items, sig, res)); if (Recent.Count > 4) Recent.RemoveAt(0); }
        return res;
    }

    private static readonly Regex IdRx = new("^[0-9a-f]{24}$", RegexOptions.Compiled);

    /// <summary>웹이 보낸 {id: 티어} 맵. 객체가 아니거나 max개를 넘으면 null. 형식이 틀린 항목(id·0~7 정수 아님)은 뺀다.</summary>
    public static Dictionary<string, int>? ParseTierMap(JsonNode? node, int max = 20000)
    {
        if (node is not JsonObject o || o.Count > max) return null;
        var res = new Dictionary<string, int>();
        foreach (var (k, v) in o)
        {
            var id = k.ToLowerInvariant();
            if (!IdRx.IsMatch(id) || v is not JsonValue jv || !jv.TryGetValue<int>(out var n) || n is < 0 or > 7) continue;
            res[id] = n;
        }
        return res;
    }

    /// <summary>1.1.6 묶음으로 옮기기: 총에서 호환 부품 표를 따라 닿는 부품(Section parts) 전부. 막힌 것은 지나가지도 않는다. 깊이 12, max개까지.</summary>
    public static IReadOnlyList<string> Parts(GearSettings g, GearItems items, string gunId, int max = 2000)
    {
        var black = BlackAll(g);
        var seen = new HashSet<string> { gunId };
        var res = new List<string>();
        var q = new Queue<(string Id, int Depth)>();
        q.Enqueue((gunId, 0));
        while (q.Count > 0 && res.Count < max)
        {
            var (cur, depth) = q.Dequeue();
            if (depth >= MaxDepth || !items.CompatibleMods.TryGetValue(cur, out var slots)) continue;
            foreach (var list in slots.Values)
                foreach (var m in list)
                {
                    if (!seen.Add(m) || !Usable(g, items, black, m)) continue;
                    if (items.Info.TryGetValue(m, out var i) && i.Section == "parts") { res.Add(m); if (res.Count >= max) return res; }
                    q.Enqueue((m, depth + 1));
                }
        }
        return res;
    }

    /// <summary>1.1.9 #10 부착물 한 줄: 부품 id, 총의 어느 칸(Root, 예: mod_pistol_grip)을 거쳐 닿는지, 총에서 몇 단계(Depth, 0 = 총에 바로).</summary>
    public sealed record CompatPart(string Id, string Root, int Depth);

    /// <summary>
    /// 1.1.9 #10 아이템 티어 → 부착물 "이 총에 맞는 것만" 보기. 설정(블랙리스트·꺼진 모드·장비 모듈 켬)과 상관없이
    /// 아이템 자료의 칸 필터(CompatibleMods)만 따라간다 — 화면에서 출처·꺼진 모드 필터를 따로 걸 수 있게. 읽기 전용.
    /// 같은 부품이 여러 칸으로 닿으면 처음(가장 얕은) 경로만 남긴다.
    /// </summary>
    public static IReadOnlyList<CompatPart> Compat(GearItems items, string gunId, int max = 4000)
    {
        var seen = new HashSet<string> { gunId };
        var res = new List<CompatPart>();
        var q = new Queue<(string Id, string Root, int Depth)>();
        if (!items.CompatibleMods.TryGetValue(gunId, out var top)) return res;
        foreach (var (slot, list) in top)
            foreach (var m in list)
                if (seen.Add(m)) q.Enqueue((m, slot, 0));
        while (q.Count > 0 && res.Count < max)
        {
            var (cur, root, depth) = q.Dequeue();
            if (items.Info.TryGetValue(cur, out var i) && i.Section == "parts") res.Add(new CompatPart(cur, root, depth));
            if (depth + 1 >= MaxDepth || !items.CompatibleMods.TryGetValue(cur, out var slots)) continue;
            foreach (var list in slots.Values)
                foreach (var m in list)
                    if (seen.Add(m)) q.Enqueue((m, root, depth + 1));
        }
        return res;
    }

    /// <summary>
    /// 프리셋 전체 판정(1.1.6 #105: 봇별 표 포함). Gravity가 입히는 봇마다 티어 t의 표(TableFor)로 서버와 같은 규칙을 쓴다:
    /// 표에 무게를 넣은 총은 자동 티어가 높아도 그 표 티어에서 쓰이므로 t에서 판정(직접 티어가 t보다 높으면 서버가 빼므로 건너뜀),
    /// 표에 없는 총은 자기 티어에서만. 부품·탄약은 표 무게 &gt; 0(직접 티어 없음)이면 티어 통과, 0이면 막힘.
    /// 같은 표·같은 막힘 규칙은 한 번만 계산하고, 같은 줄(종류·아이템·칸·티어)은 봇 표 키를 합친다.
    /// 정렬: 직접 정한 것(직접 티어·표에 넣음) 먼저 → 티어 → 종류 → id.
    /// </summary>
    public static IReadOnlyList<Need> Check(GearSettings g, GearItems items, IReadOnlyDictionary<string, int> itemTier) =>
        Check(g, items, itemTier, true);

    /// <summary>
    /// 1.1.8 겹치는 줄 빼기: 마운트 줄은 같은 티어 조준경 줄(cover가 참인 것)이 같은 부품을 모두 옮기자고 하면,
    /// 선택 칸 줄은 같은 총·티어 조준경 줄이 같은 부품을 옮기자고 하면 뺀다(조준경 마운트 칸이 선택 칸인 경우).
    /// </summary>
    private static List<Need> Dedupe(List<Need> list, Func<Need, bool> cover)
    {
        var scopes = list.Where(n => n.Kind == "scope" && cover(n)).ToList();
        return list.Where(n => n.Kind switch
        {
            "mount" => !scopes.Any(s => s.Tier == n.Tier && n.Suggest.All(f => s.Suggest.Any(x => x.Id == f.Id))),
            "optional" => !list.Any(s => s.Kind == "scope" && s.ItemId == n.ItemId && s.Tier == n.Tier && n.Suggest.All(f => s.Suggest.Any(x => x.Id == f.Id))),
            _ => true
        }).ToList();
    }

    private static IReadOnlyList<Need> Check(GearSettings g, GearItems items, IReadOnlyDictionary<string, int> itemTier, bool dedupe)
    {
        var cand = items.Info.Where(kv => (kv.Value.Section == "weapons" && kv.Value.Slot != "scabbard") || kv.Value.RequiredSlots is { Count: > 0 })
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        // 1.1.8 마운트 판정 대상: 직접 티어를 정한 부착물(자동 티어끼리는 수백 줄이 되므로 보지 않는다).
        var parts = items.Info.Where(kv => kv.Value.Section == "parts" && itemTier.TryGetValue(kv.Key, out var pt) && pt is >= 1 and <= 7)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key).ToList();
        var ctxs = new Dictionary<string, Ctx>();
        var sigs = new Dictionary<GearTable, string>(ReferenceEqualityComparer.Instance);
        var done = new HashSet<string>();
        var res = new Dictionary<string, Need>();
        var bots = new Dictionary<string, SortedSet<string>>();
        var all = BlackAll(g);
        foreach (var roleId in ConfigModel.GearRoleIds)
        {
            var role = g.RoleFor(roleId);
            if (!role.On) continue;
            var group = GearDefaults.GroupOf(roleId);
            string key = g.Tables.ContainsKey(roleId) ? roleId : group;
            bool pmc = roleId is "usec" or "bear";
            bool questOff = !role.Quest, modOff = g.ModPmcOnly && !pmc, scav = group == "scavs";
            for (int t = 0; t < 7; t++)
            {
                // 1.2.0 #12: 티어 제한 항목이 있어 막힌 목록을 티어마다 만든다(제한 없으면 티어마다 같아 Ctx는 그대로 재사용).
                var black = GearApply.BlackFor(g, new GearPick(roleId, group, t, pmc));
                black.UnionWith(all);
                var bsig = string.Join(",", black.Order(StringComparer.Ordinal)) + "#" + questOff + modOff + scav;
                var table = g.TableFor(roleId, t);
                if (!sigs.TryGetValue(table, out var tsig)) sigs[table] = tsig = TableSig(table);
                var rules = tsig + "#" + bsig + "#" + table.Only;
                if (!done.Add(key + "#" + t + "#" + rules)) continue;
                if (!ctxs.TryGetValue(rules, out var ctx))
                    ctxs[rules] = ctx = new Ctx(g, items, itemTier, black, table, table.Only, questOff, modOff, scav);
                ctx.SetTable(table);
                ctx.UseReach = parts.Count > 64;
                var found = new List<(Need N, bool Use)>();
                foreach (var (id, info) in cand)
                {
                    if (!ctx.Ok(id)) continue;
                    var use = ctx.Use(id, info, t);
                    if (use == null) continue;
                    foreach (var n in ctx.Judge(id, info, t)) found.Add((n, use.Value));
                }
                foreach (var id in parts)
                    if (ctx.Tier(id) == t && ctx.Ok(id) && ctx.MountNeed(id, t) is { } mn) found.Add((mn, false));
                foreach (var (n, used) in found)
                {
                    var n2 = used ? n with { Manual = true, Table = true } : n;
                    if (res.TryGetValue(n2.Key, out var old))
                        res[n2.Key] = old with { Manual = old.Manual || n2.Manual, Table = old.Table || n2.Table };
                    else res[n2.Key] = n2;
                    if (!bots.TryGetValue(n2.Key, out var bs)) bots[n2.Key] = bs = new SortedSet<string>(StringComparer.Ordinal);
                    bs.Add(key);
                }
            }
        }
        var outList = res.Values.Select(n => n with { Bots = bots[n.Key].ToList() }).ToList();
        // 점검 목록: 마운트 줄은 직접 정한 총의 조준경 줄(같은 위 목록에 보이는 것)과 겹칠 때만 뺀다 — 자동 티어 총 줄은 접힌 칸이라 삼키면 안 보임.
        if (dedupe) outList = Dedupe(outList, n => n.Manual);
        return outList.OrderByDescending(n => n.Manual).ThenBy(n => n.Tier).ThenBy(n => n.Kind, StringComparer.Ordinal)
            .ThenBy(n => n.ItemId, StringComparer.Ordinal).ThenBy(n => n.Slot, StringComparer.Ordinal).ToList();
    }

    /// <summary>판정에 영향을 주는 표 내용(부품·탄약 무게). 무기·방어구 목록은 Use가 표마다 직접 본다.</summary>
    private static string TableSig(GearTable t) => string.Join(";", t.Pools.Where(kv => kv.Key.StartsWith("parts/") || kv.Key.StartsWith("ammo/"))
        .OrderBy(kv => kv.Key, StringComparer.Ordinal)
        .Select(kv => kv.Key + "=" + string.Join(",", kv.Value.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + x.Value.ToString(CultureInfo.InvariantCulture)))));

    private sealed class Ctx(GearSettings g, GearItems items, IReadOnlyDictionary<string, int> itemTier, HashSet<string> black,
        GearTable? rulesTable = null, bool onlyMods = false, bool questOff = false, bool modOff = false, bool scav = false)
    {
        private Dictionary<string, List<string>>? _ammo;
        private readonly Dictionary<(string, int), List<Need>> _memo = [];
        private Dictionary<string, bool> _controls = [];
        private Ctx? _base;
        /// <summary>장비 목록을 볼 표(같은 부품·탄약 규칙을 쓰는 표끼리 이 Ctx를 함께 쓴다). 부품·탄약 무게는 rulesTable에서.</summary>
        private GearTable? _equip;
        public void SetTable(GearTable t) { if (!ReferenceEquals(_equip, t)) { _equip = t; _controls = []; } }
        /// <summary>표 무게를 빼고 같은 막힘 규칙만 쓰는 판정(표 0%가 경로를 막았는지 가리는 데 씀).</summary>
        private Ctx Base => _base ??= new Ctx(g, items, itemTier, black, null, onlyMods, questOff, modOff, scav);

        /// <summary>서버 GearContext.Blocked + 표에서 0%로 막은 부품·탄약.</summary>
        public bool Ok(string id)
        {
            if (!Usable(g, items, black, id)) return false;
            if (!items.Info.TryGetValue(id, out var i)) return true;
            if (i.Mod && (onlyMods || modOff)) return false;
            if (i.Quest && questOff) return false;
            return TableW(id) is not <= 0;
        }

        /// <summary>표 무게: 부품·탄약만(장비는 Use). 표가 없거나 표에 없으면 null.</summary>
        private double? TableW(string id) => rulesTable != null && items.Info.TryGetValue(id, out var i) && i.Section is "parts" or "ammo"
            ? GearPools.Weight(rulesTable, i, id) : null;
        private bool TablePass(string id) => !Manual(id) && TableW(id) is > 0;

        /// <summary>티어 t 봇이 이 아이템을 쓰는지: true = 표에 넣어서(그 티어에서), false = 자동(자기 티어일 때만 판정), null = 안 씀.</summary>
        public bool? Use(string id, ItemInfo info, int t)
        {
            var (pos, auto) = Weigh(id, info);
            if (pos) return Manual(id) && Tier(id) > t ? null : true;
            return auto && Tier(id) == t ? false : null;
        }

        /// <summary>1.1.8: 티어 t 봇이 이 장비(총·헬멧 등)를 쓸 수 있는지 — 표에 넣었거나(직접 티어가 t보다 높으면 서버가 뺌), 표가 안 정하면 티어 ≤ t.</summary>
        private bool UsedAt(string id, ItemInfo info, int t)
        {
            if (!Ok(id)) return false;
            var (pos, auto) = Weigh(id, info);
            if (pos) return !(Manual(id) && Tier(id) > t);
            return auto && Tier(id) <= t;
        }

        private readonly Dictionary<(GearTable?, int), HashSet<string>> _reach = [];
        /// <summary>1.1.8: 직접 티어 부착물이 많을 때만 티어별 도달 집합으로 먼저 거른다(적을 때는 집합 만들기가 더 느림 — 실서버 묻기 0.3초 넘음).</summary>
        public bool UseReach { get; set; }

        /// <summary>1.1.8: 티어 t 봇의 장비에서 티어 안 부품만 따라 닿는 부품 전부(장비 표·티어마다 한 번). 마운트 판정을 빨리 거르는 데 쓴다.</summary>
        private HashSet<string> Reach(int t)
        {
            if (_reach.TryGetValue((_equip, t), out var set)) return set;
            set = [];
            var q = new Queue<(string Id, int Depth)>();
            foreach (var (id, info) in items.Info)
                if (Root(info) && items.CompatibleMods.ContainsKey(id) && UsedAt(id, info, t)) q.Enqueue((id, 0));
            while (q.Count > 0)
            {
                var (cur, depth) = q.Dequeue();
                if (depth >= MaxDepth || !items.CompatibleMods.TryGetValue(cur, out var slots)) continue;
                foreach (var list in slots.Values)
                    foreach (var m in list)
                        if (!set.Contains(m) && items.Info.TryGetValue(m, out var mi) && mi.Section == "parts" && Ok(m) && TierPass(m, t))
                        { set.Add(m); q.Enqueue((m, depth + 1)); }
            }
            return _reach[(_equip, t)] = set;
        }

        /// <summary>1.1.8 실서버: 봇이 몸에 다는 장비(총·방어구 칸이 있는 것)만 부착물 길의 출발점. 보관함 같은 loot 아이템도 부착물을 받는 칸이 있어 '달 곳 있음'으로 잘못 끝났다(M21).</summary>
        private static bool Root(ItemInfo info) => info.Section is "weapons" or "armor" && info.EquipmentSlots.Any();

        /// <summary>표 무게로 본 장비 사용: Pos = 표에 무게 &gt; 0으로 넣음, Auto = 표가 그 칸을 정하지 않음(아이템 티어를 따름).</summary>
        private (bool Pos, bool Auto) Weigh(string id, ItemInfo info)
        {
            bool pos = false, auto = false;
            if ((_equip ?? rulesTable) is { } table)
            {
                IEnumerable<string?> slots = info.EquipmentSlots.Any() ? info.EquipmentSlots.Select(x => (string?)x) : new string?[] { null };
                foreach (var slot in slots)
                {
                    bool here = true;
                    if (slot != null && !_controls.TryGetValue(slot, out here)) _controls[slot] = here = GearPools.Controls(table, slot, items);
                    var w = GearPools.Weight(table, info, id, slot, here);
                    if (w is > 0) pos = true; else if (w == null) auto = true;
                }
            }
            else auto = true;
            return (pos, auto);
        }

        /// <summary>
        /// 1.1.8 마운트 판정(외부 제보 11-30: 조준경을 T3에 넣었는데 그 조준경을 다는 마운트가 T5라 묻지 않음).
        /// 직접 티어 t를 정한 부착물이 티어 t 봇의 장비(총·헬멧 등)에 실제로 달릴 수 있는지 거꾸로 따라간다:
        /// 부착물 → 그것을 받는 부품(마운트·레일…) → … → 티어 t에서 쓰는 장비. 위 티어 중간 부품 수가 가장 적은 길을 찾고,
        /// 그 부품들을 t로 옮기자고 제안한다. 장비 자체는 옮기자고 하지 않는다(그 티어 장비 중 달 곳이 아예 없으면 문제로 보지 않음).
        /// </summary>
        public Need? MountNeed(string id, int t)
        {
            if (!g.PartTiers || (UseReach && Reach(t).Contains(id))) return null;
            var parents = ParentsOf(items);
            var best = new Dictionary<string, (int C, int T, double P)>();
            var prev = new Dictionary<string, string>();
            var cmp = Comparer<(int C, int T, double P)>.Create((a, b) => a.C != b.C ? a.C.CompareTo(b.C) : a.T != b.T ? a.T.CompareTo(b.T) : a.P.CompareTo(b.P));
            var pq = new PriorityQueue<(string Id, int Depth), (int C, int T, double P)>(cmp);
            best[id] = (0, 0, 0);
            pq.Enqueue((id, 0), (0, 0, 0));
            int visits = 0;
            string? end = null;
            while (pq.TryDequeue(out var cur, out var cost))
            {
                if (best[cur.Id] != cost) continue;
                if (cur.Id != id && (!items.Info.TryGetValue(cur.Id, out var ci) || ci.Section != "parts")) { end = cur.Id; break; } // 장비에 닿음(Root만 넣음)
                if (++visits > MaxVisitUp || cur.Depth >= MaxDepth || !parents.TryGetValue(cur.Id, out var ps)) continue;
                foreach (var p in ps)
                {
                    if (p == id || !items.Info.TryGetValue(p, out var pi)) continue;
                    bool part = pi.Section == "parts";
                    if (part ? !Ok(p) : !Root(pi) || !UsedAt(p, pi, t)) continue;
                    bool up = part && !TierPass(p, t);
                    var nc = up ? (cost.C + 1, cost.T + Tier(p), cost.P + Price(p)) : cost;
                    if (best.TryGetValue(p, out var old) && cmp.Compare(old, nc) <= 0) continue;
                    best[p] = nc; prev[p] = cur.Id;
                    pq.Enqueue((p, cur.Depth + 1), nc);
                }
            }
            if (end == null) return null; // 그 티어 장비 중 달 곳이 아예 없음 = 장비와 함께 위 티어에서 나옴(문제 아님)
            var lift = new List<string>();
            for (var x = prev[end]; x != id; x = prev[x]) if (!TierPass(x, t)) lift.Add(x);
            return lift.Count == 0 ? null : Make("mount", id, t, null, lift, null);
        }

        /// <summary>
        /// 1.1.8 선택 칸: 총에 바로 달린 선택 칸(필수·조준경·야투경·방탄판 칸 제외)의 부품 후보가 모두 티어 t 위.
        /// 서버는 이때 가장 낮은 티어 부품을 되살려 달아 주므로(봇은 정상) 티어가 엄격히 지켜지지 않는다는 참고다.
        /// 자동 티어끼리는 수백 줄이 되므로 총이나 후보 중 하나라도 직접 티어를 정했을 때만 알린다.
        /// </summary>
        public IEnumerable<Need> OptionalNeeds(string id, ItemInfo info, int t)
        {
            if (!g.PartTiers || !items.CompatibleMods.TryGetValue(id, out var slots)) yield break;
            foreach (var (slot, raw) in slots.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var s = slot.ToLowerInvariant();
                if (PlateSlots.Contains(s) || info.RequiredSlots?.Contains(s) == true || s.StartsWith("mod_scope") || s.StartsWith("mod_nvg")) continue;
                var cand = raw.Where(c => Ok(c) && items.Info.TryGetValue(c, out var ci) && ci.Section == "parts").ToList();
                if (cand.Count == 0 || cand.Any(c => TierPass(c, t)) || !(Manual(id) || cand.Any(Manual))) continue;
                yield return Make("optional", id, t, slot, [Lowest(cand)], null);
            }
        }

        /// <summary>아이템 하나를 티어 t에서 판정(조준경·탄약·필수 칸). 같은 규칙 안에서는 한 번만 계산한다.</summary>
        public IReadOnlyList<Need> Judge(string id, ItemInfo info, int t)
        {
            if (_memo.TryGetValue((id, t), out var l)) return l;
            l = [];
            bool gun = info.Section == "weapons" && info.Slot != "scabbard";
            // 권총은 조준경 없이 나오는 게 보통이라 조준경 판정은 하지 않는다(1.1.6 실서버: 봇별 표 권총이 줄을 채움).
            if (gun && info.Slot != "holster" && ScopeNeed(id, t) is { } sc) l.Add(sc);
            if (gun && AmmoNeed(id, info, t) is { } a) l.Add(a);
            if (info.RequiredSlots is { Count: > 0 }) l.AddRange(RequiredNeeds(id, info, t));
            if (gun && info.Slot != "holster") l.AddRange(OptionalNeeds(id, info, t)); // 권총은 조준경 판정과 같은 이유로 뺌
            return _memo[(id, t)] = l;
        }
        public int Tier(string id) => Tier0(items, itemTier, id, g.PartsShift, g.InheritTier);
        private bool Manual(string id) => itemTier.TryGetValue(id, out var t) && t is >= 1 and <= 7;
        private double Price(string id) => items.Info.TryGetValue(id, out var i) ? i.Price : 0;
        private TierCaps Caps(int t) => g.Tiers[Math.Clamp(t, 0, g.Tiers.Count - 1)];

        /// <summary>부품 티어 거르기(GearApply.AboveTier와 같은 범위): 부품만, 부착물 티어 켜짐일 때만, 탄창은 직접 티어가 있거나 대용량일 때만.</summary>
        public bool TierPass(string id, int t)
        {
            if (!items.Info.TryGetValue(id, out var i) || i.Section != "parts" || !g.PartTiers) return true;
            if (i.Slot == "magazine" && !Manual(id) && !GearApply.BigMag(i)) return true;
            if (TablePass(id)) return true;
            return Tier(id) <= t;
        }

        private string Lowest(IEnumerable<string> ids) =>
            ids.OrderBy(Tier).ThenBy(Price).ThenBy(x => x, StringComparer.Ordinal).First();

        private Need Make(string kind, string id, int t, string? slot, IReadOnlyList<string> lift, string? note) =>
            new(kind, id, t + 1, slot, lift.Select(x => new NeedFix(x, Tier(x) + 1, t + 1)).ToList(), note,
                Manual(id) || lift.Any(Manual));

        private bool ScopeEnd(string id, int t)
        {
            if (!items.Info.TryGetValue(id, out var x) || x.Section != "parts" || x.Slot != "scope") return false;
            bool thermal = (x.Thermal || g.ThermalAdd.Contains(id)) && !g.ThermalRemove.Contains(id);
            if (thermal) return g.ThermalsT7 && t == 6; // 서버 ThermalOk의 판과 무관한 부분(밤 확률은 보지 않음)
            return !x.LongScope || Caps(t).LongScope > 0;
        }

        /// <summary>
        /// 총에서 호환 부품 표를 따라 조준경까지. 비용 = (티어 위 고리 수, 그 고리 티어 합, 가격 합)을 사전순으로 비교하는 최단 경로.
        /// 막힌 부품은 지나가지 않는다. 깊이 12·방문 512에서 멈춘다.
        /// </summary>
        public (bool HasAny, bool Ok, IReadOnlyList<string> Lift) ScopePath(string gunId, int t)
        {
            var best = new Dictionary<string, (int C, int T, double P)>();
            var prev = new Dictionary<string, string>();
            var pq = new PriorityQueue<(string Id, int Depth), (int C, int T, double P)>(
                Comparer<(int C, int T, double P)>.Create((a, b) => a.C != b.C ? a.C.CompareTo(b.C) : a.T != b.T ? a.T.CompareTo(b.T) : a.P.CompareTo(b.P)));
            best[gunId] = (0, 0, 0);
            pq.Enqueue((gunId, 0), (0, 0, 0));
            int visits = 0;
            string? end = null;
            while (pq.TryDequeue(out var cur, out var cost))
            {
                if (best[cur.Id] != cost) continue; // 더 좋은 값으로 이미 처리함
                if (cur.Id != gunId && ScopeEnd(cur.Id, t)) { end = cur.Id; break; } // 첫 조준경 = 가장 싼 경로
                if (++visits > MaxVisit || cur.Depth >= MaxDepth) continue;
                if (!items.CompatibleMods.TryGetValue(cur.Id, out var slots)) continue;
                foreach (var list in slots.Values)
                    foreach (var m in list)
                    {
                        if (m == gunId || !Ok(m)) continue;
                        bool up = !TierPass(m, t);
                        var nc = up ? (cost.C + 1, cost.T + Tier(m), cost.P + Price(m)) : cost;
                        if (best.TryGetValue(m, out var old) && pq.Comparer.Compare(old, nc) <= 0) continue;
                        best[m] = nc; prev[m] = cur.Id;
                        pq.Enqueue((m, cur.Depth + 1), nc);
                    }
            }
            if (end == null) return (false, false, []);
            var lift = new List<string>();
            for (var x = end; x != gunId; x = prev[x]) if (!TierPass(x, t)) lift.Add(x);
            lift.Reverse();
            return (true, lift.Count == 0, lift);
        }

        public Need? ScopeNeed(string id, int t)
        {
            if (!g.PartTiers) return null;
            var (any, ok, lift) = ScopePath(id, t);
            if (!any && rulesTable != null && Base.ScopePath(id, t).HasAny) return Make("scope", id, t, null, [], "table"); // 표 0%가 경로를 막음
            return any && !ok ? Make("scope", id, t, null, lift, null) : null;
        }

        public Need? AmmoNeed(string id, ItemInfo gun, int t)
        {
            if (gun.Caliber.Length == 0) return null;
            _ammo ??= items.Info.Where(kv => kv.Value.Section == "ammo" && Ok(kv.Key))
                .GroupBy(kv => kv.Value.Slot).ToDictionary(gr => gr.Key, gr => gr.Select(kv => kv.Key).ToList());
            if (!_ammo.TryGetValue(gun.Caliber, out var cand) || cand.Count == 0)
                return rulesTable != null && Base.HasAmmo(gun.Caliber) ? Make("ammo", id, t, null, [], "table") : null; // 표에서 그 구경 탄을 모두 0%
            double cap = scav ? Math.Min(Caps(t).Pen, g.ScavPenCap) : Caps(t).Pen;
            var underCap = cand.Where(a => items.Info[a].Pen <= cap).ToList();
            if (underCap.Any(a => Tier(a) <= t || TablePass(a))) return null;
            return underCap.Count > 0
                ? Make("ammo", id, t, null, [Lowest(underCap)], null)
                : Make("ammo", id, t, null, [], "pen:" + cap.ToString(CultureInfo.InvariantCulture));
        }

        public bool HasAmmo(string caliber) => items.Info.Any(kv => kv.Value.Section == "ammo" && kv.Value.Slot == caliber && Ok(kv.Key));

        public IEnumerable<Need> RequiredNeeds(string id, ItemInfo info, int t)
        {
            if (!items.CompatibleMods.TryGetValue(id, out var slots)) yield break;
            foreach (var (slot, raw) in slots.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var s = slot.ToLowerInvariant();
                if (PlateSlots.Contains(s) || info.RequiredSlots?.Contains(s) != true) continue;
                var cand = raw.Where(Ok).ToList();
                if (cand.Count == 0 || cand.Any(c => TierPass(c, t))) continue;
                yield return Make("required", id, t, slot, [Lowest(cand)], null);
            }
        }
    }
}
