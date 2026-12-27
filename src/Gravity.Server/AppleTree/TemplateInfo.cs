namespace Gravity.AppleTree;

/// <summary>부착물 자리 하나: 이름(mod_scope 등)·필수·필터(아이템 id 또는 분류 id).</summary>
public sealed record TplSlot(string Name, bool Required, string[] Filter);
/// <summary>격자 하나: 이름·가로(H)·세로(V)·넣을 수 있는 것·뺀 것(분류 id 포함, 비어 있으면 아무거나).</summary>
public sealed record TplGrid(string Name, int H, int V, string[] Filter, string[] Excluded);
/// <summary>템플릿 한 개를 필요한 만큼만 줄인 것. IsNode = 분류(아이템이 아님).</summary>
/// Layout = 게임 화면 격자 배치 이름(템플릿 GridLayoutName, 없으면 null — 게임이 격자를 차례로 늘어놓음).
public sealed record TplNode(string Id, string Parent, bool IsNode, TplSlot[] Slots, TplGrid[] Grids, int W, int H, string? Layout = null)
{
    /// <summary>넣을 수 있는 탄(무기 약실 Chambers + 탄창 탄 칸 Cartridges 필터, 분류 id 포함). 5차 후기 "맞는 탄창·탄약만" 거르기.</summary>
    public string[] Ammo { get; init; } = [];
    /// <summary>같이 못 다는 아이템(템플릿 ConflictingItems). 7차 후기: 완충 튜브 손잡이 + 튜브 개머리판 같은 짝을 고르기에서 막음.</summary>
    public string[] Conflicts { get; init; } = [];
}
/// <summary>팝업 카드용 짧은 정보. Source = 모드 출처("vanilla"면 바닐라).</summary>
/// Weight(kg)·Ergo·Recoil = 세트 합계, Pen·Dmg = 탄 표, ArmorClass·Blind(섬광 차단 0~1) = 세트 요약(12-14 후기).
/// Material·Durability·Zones = 방탄 표(4차 후기): 재질(ArmorMaterial 이름), 최대 내구도, 막는 부위(ArmorColliders + ArmorPlateColliders).
public sealed record ItemBrief(string Ko, string En, int W, int H, double Price, string Source, int Cap = 0,
    double Weight = 0, double Ergo = 0, double Recoil = 0, int Pen = 0, double Dmg = 0, int ArmorClass = 0, double Blind = 0,
    double RecoilUp = 0, double RecoilBack = 0, double Coi = 0, double Acc = 0, double Vel = 0, int Rof = 0,
    string? Material = null, double Durability = 0, string[]? Zones = null);
/// <summary>기본 프리셋 트리 항목 하나(게임 프리셋 그대로 — 페이지가 새 id로 바꿔 넣는다).</summary>
public sealed record PresetItem(string Id, string Tpl, string? ParentId, string? SlotId);
/// <summary>탭에 주는 자리: 후보는 분류를 펼친 실제 아이템 id.</summary>
public sealed record SlotEntry(string Name, bool Required, string[] Candidates);

/// <summary>
/// 게임 템플릿에서 부착물 자리와 격자 자료를 꺼낸다. 칸 이름·부모 id를 박아 넣지 않는다 —
/// 격자가 있는 물건이면 어느 칸이든(조끼·가방·완장 벨트 등, Pack 'n' Strap 이식 대비) 같은 길로 다룬다.
/// </summary>
public sealed class TemplateInfo
{
    private const int MaxDepth = 30;
    private readonly Dictionary<string, TplNode> _t = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string[]> _expand = new(StringComparer.OrdinalIgnoreCase);

    public TemplateInfo(IEnumerable<TplNode> nodes)
    {
        foreach (var n in nodes) _t[n.Id] = n;
    }

    public TplNode? Get(string id) => _t.GetValueOrDefault(id);

    /// <summary>
    /// 게임 화면 배치 이름마다 격자 크기(가로·세로, 템플릿 격자 순서). 같은 이름을 여러 아이템이 쓰면 격자가 가장 많은 것.
    /// 클라가 그 크기로 배치 프리팹을 펴서 위치를 잰다.
    /// </summary>
    public IReadOnlyDictionary<string, (int H, int V)[]> LayoutNames()
    {
        var d = new Dictionary<string, (int, int)[]>(StringComparer.Ordinal);
        foreach (var n in _t.Values)
        {
            if (n.IsNode || string.IsNullOrWhiteSpace(n.Layout) || n.Grids.Length == 0) continue;
            if (!d.TryGetValue(n.Layout, out var cur) || cur.Length < n.Grids.Length) d[n.Layout] = n.Grids.Select(g => (g.H, g.V)).ToArray();
        }
        return d;
    }

    /// <summary>id가 baseId이거나 그 아래 분류에 속하면 참(부모를 최대 30단계까지 올라감).</summary>
    public bool IsA(string id, string baseId)
    {
        var cur = id;
        for (var i = 0; i < MaxDepth && !string.IsNullOrEmpty(cur); i++)
        {
            if (string.Equals(cur, baseId, StringComparison.OrdinalIgnoreCase)) return true;
            cur = _t.TryGetValue(cur, out var n) ? n.Parent : null;
        }
        return false;
    }

    /// <summary>
    /// 고르기 창 "종류" 거르기(3차 후기 4번): 게임 기본 분류를 위에서부터 보고 처음 맞는 종류 이름.
    /// 주사기는 약보다, 탄 상자는 탄보다 먼저 본다. 어디에도 안 맞으면 "other".
    /// </summary>
    public static readonly (string Kind, string Base)[] KindBases =
    [
        ("weapon", "5422acb9af1c889c16000029"), ("melee", "5447e1d04bdc2dff2f8b4567"), ("grenade", "543be6564bdc2df4348b4568"),
        ("ammobox", "543be5cb4bdc2deb348b4568"), ("ammo", "5485a8684bdc2da71d8b4567"), ("magazine", "5448bc234bdc2d3c308b4569"),
        ("stim", "5448f3a64bdc2d60728b456a"), ("med", "543be5664bdc2dd4348b4569"), ("food", "543be6674bdc2df1348b4569"),
        ("key", "543be5e94bdc2df1348b4568"), ("money", "543be5dd4bdc2deb348b4569"), ("info", "5448ecbe4bdc2d60728b4568"),
        ("plate", "644120aa86ffbe10ee032b6f"), ("plate", "65649eb40bf0ed77b8044453"), ("mod", "5448fe124bdc2da5018b4567"),
        ("container", "5795f317245977243854e041"), ("container", "5671435f4bdc2d96058b4569"), ("gear", "543be5f84bdc2dd4348b456a"),
        ("barter", "5448eb774bdc2d0a728b4567"),
    ];

    /// <summary>이 아이템의 종류(KindBases 이름). 템플릿에 없으면 null.</summary>
    public string? Kind(string id)
    {
        if (!_t.TryGetValue(id, out var n) || n.IsNode) return null;
        foreach (var (kind, b) in KindBases) if (IsA(id, b)) return kind;
        return "other";
    }

    /// <summary>아이템 id는 그대로, 분류 id는 그 아래 아이템 전부로. 템플릿에 없는 id는 뺀다. 순서 유지·중복 없음.</summary>
    public string[] Expand(IEnumerable<string> ids)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
        {
            if (!_t.TryGetValue(id, out var n)) continue;
            if (!n.IsNode) { if (seen.Add(n.Id)) list.Add(n.Id); continue; }
            if (!_expand.TryGetValue(n.Id, out var under))
                _expand[n.Id] = under = _t.Values.Where(x => !x.IsNode && IsA(x.Id, n.Id)).Select(x => x.Id).Order(StringComparer.Ordinal).ToArray();
            foreach (var u in under) if (seen.Add(u)) list.Add(u);
        }
        return list.ToArray();
    }

    /// <summary>
    /// 무기들에 맞는 탄창(mod_magazine 자리 후보)과 탄약(약실 + 그 탄창들의 탄 칸). 모르는 무기는 건너뛴다. 각각 순서 유지·중복 없음.
    /// </summary>
    public (string[] Mags, string[] Ammo) Compat(IEnumerable<string> weapons)
    {
        var mags = new List<string>(); var ammo = new List<string>();
        foreach (var w in weapons)
        {
            if (!_t.TryGetValue(w, out var n) || n.IsNode) continue;
            var m = Expand(n.Slots.Where(s => s.Name.StartsWith("mod_magazine", StringComparison.OrdinalIgnoreCase)).SelectMany(s => s.Filter));
            mags.AddRange(m);
            ammo.AddRange(Expand(n.Ammo));
            foreach (var x in m) if (_t.TryGetValue(x, out var mn)) ammo.AddRange(Expand(mn.Ammo));
        }
        return (mags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), ammo.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>이 아이템의 부착물 자리. 템플릿에 없으면 null.</summary>
    public List<SlotEntry>? Slots(string tpl) =>
        _t.TryGetValue(tpl, out var n) ? n.Slots.Select(s => new SlotEntry(s.Name, s.Required, Expand(s.Filter))).ToList() : null;

    public bool HasGrids(string tpl) => _t.TryGetValue(tpl, out var n) && n.Grids.Length > 0;

    /// <summary>그릇(tpl)의 격자 중 item이 필터를 통과하는 격자 이름(크기는 따지지 않음 — 자리는 탭이 찾음).</summary>
    public string[] GridsFor(string tpl, string item) =>
        _t.TryGetValue(tpl, out var n) ? n.Grids.Where(g => Fits(g, item)).Select(g => g.Name).ToArray() : [];

    /// <summary>그릇(tpl)의 격자(name)에 넣을 수 있는 실제 아이템 id(필터 통과 + 눕히든 세우든 크기가 들어감). 그릇·격자가 없으면 null.</summary>
    public string[]? GridItems(string tpl, string name)
    {
        if (!_t.TryGetValue(tpl, out var n) || n.Grids.FirstOrDefault(g => g.Name == name) is not { } g) return null;
        return _t.Values.Where(x => !x.IsNode && ((x.W <= g.H && x.H <= g.V) || (x.H <= g.H && x.W <= g.V)) && Fits(g, x.Id))
            .Select(x => x.Id).Order(StringComparer.Ordinal).ToArray();
    }

    private const string ItemRoot = "54009119af1c881c07000029";

    /// <summary>
    /// 이 격자가 정해진 종류만 받으면 그 종류(분류 id 먼저, 그다음 아이템 id). 아무거나 받으면 빈 배열.
    /// 이미 더 넓은 분류가 목록에 있으면 그 아래 것은 뺀다(의약품이 있으면 구급키트는 안 적음).
    /// </summary>
    public string[] OnlyTypes(TplGrid g)
    {
        var known = g.Filter.Where(_t.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (g.Filter.Length == 0 || known.Any(f => string.Equals(f, ItemRoot, StringComparison.OrdinalIgnoreCase))) return [];
        return known.Where(f => !known.Any(o => !string.Equals(o, f, StringComparison.OrdinalIgnoreCase) && IsA(f, o)))
            .OrderBy(f => _t[f].IsNode ? 0 : 1).ToArray();
    }

    /// <summary>종류는 맞지만 이 격자보다 큰 아이템(제한 있는 격자에서 거절 이유를 가르는 데 씀).</summary>
    public string[] TooBig(TplGrid g) =>
        _t.Values.Where(x => !x.IsNode && !((x.W <= g.H && x.H <= g.V) || (x.H <= g.H && x.W <= g.V)) && Fits(g, x.Id)).Select(x => x.Id).ToArray();

    /// <summary>세트에서 그 칸이 받지 않는 종류인데 들어 있는 물건: (장비 칸, 물건 _id, 물건 tpl). 봇에게 입힐 때 빠진다.</summary>
    public List<(string Slot, string Id, string Tpl)> Misplaced(Gravity.Gear.LoadoutSet set)
    {
        var bad = new List<(string, string, string)>();
        foreach (var (key, slot) in set.Slots)
            foreach (var items in slot.Alts.Select(a => a.Items).Prepend(slot.Items))
            {
                if (items.FirstOrDefault() is not { } root || !_t.TryGetValue(root.Tpl, out var box)) continue;
                foreach (var it in items)
                    if (it.ParentId == root.Id && it.Loc != null && box.Grids.FirstOrDefault(g => g.Name == it.SlotId) is { } g && _t.ContainsKey(it.Tpl) && !Fits(g, it.Tpl))
                        bad.Add((key, it.Id, it.Tpl));
            }
        return bad;
    }

    /// <summary>이 격자에 item을 넣을 수 있는지(필터가 비면 아무거나, 뺀 분류에 속하면 안 됨).</summary>
    public bool Fits(TplGrid g, string item) =>
        _t.ContainsKey(item)
        && (g.Filter.Length == 0 || g.Filter.Any(f => IsA(item, f)))
        && !g.Excluded.Any(f => IsA(item, f));
}
