using System.Text.Json;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace Gravity.Gear;

/// <summary>서버 시작 때 SPT DB에서 아이템 정보·자동 티어를 만든다(읽기만).</summary>
public static class GearItemsBuilder
{
    private const string WeaponBase = "5422acb9af1c889c16000029";
    private const string StationaryWeaponBase = "6ae86457db4fb4804a063189"; // 거치 무기(AGS-30·NSV·PKTM) — 봇 장비 후보에서 뺀다
    internal static readonly System.Text.RegularExpressions.Regex DoNotUseName = new(@"DO[ _]NOT[ _]USE", System.Text.RegularExpressions.RegexOptions.CultureInvariant); // 게임 표시는 대문자 — 보통 문장의 'Do not use'는 거르지 않는다
    private const string ThermalBase = "5d21f59b6dbe99052b54ef83"; // 열화상 고글(T-7)
    // 2.0.0(외부 제보: 해독된 플래시 드라이브·백신·일기를 든 봇): 퀘스트 분류(QuestItem·Completable 노드) 아래에는
    // QuestItem 표시가 꺼진 아이템이 있다(QuestItem 노드 19개, 쪽지·테이프 대부분). 표시와 분류 둘 다 퀘스트로 본다.
    private static readonly string[] QuestBases = ["6a96adbd3d3dd4f0d102a724", "664b81bfa322b5b99a037a03"];
    private const string SpecialScope = "55818aeb4bdc2ddc698b456a"; // 열화상·야간 조준경(야간 조준경·야투경은 열화상 아님)
    // 특수 조준경 바로 아래 중 열화상(SPT 데이터에 열화상 표시 칸이 없어 이름으로 가름, 판정 48).
    private static readonly System.Text.RegularExpressions.Regex ThermalName = new("reap|flir|thermal|t12|zeus|ultima|shakhin|torrey", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly string[] LongScopeBases = ["55818ae44bdc2dde698b456c", "55818add4bdc2d5b648b456f", "55818aeb4bdc2ddc698b456a"];
    private static readonly string[] PlateBases = ["644120aa86ffbe10ee032b6f", "65649eb40bf0ed77b8044453"];
    private static readonly HashSet<string> PlateSlotNames = ["front_plate", "back_plate", "left_side_plate", "right_side_plate"];

    /// <summary>SPT 원본 items.json의 아이템 id(모드 아이템 구분용). 못 읽으면 null(모드 구분 끔).</summary>
    public static HashSet<string>? VanillaIds(string? sptDataDir) => ReadVanilla(sptDataDir).Ids;

    private const string AmmoBase = "5485a8684bdc2da71d8b4567";

    /// <summary>
    /// SPT 원본 items.json 한 번 읽기: 아이템 id와 1.1.2 탄약 원본 한 칸 크기(StackMaxSize, 구경별 최대값 포함).
    /// 디스크 원본이라 SVM 등이 메모리에서 바꾼 값이 아니다. 못 읽으면 (null, 빈 표).
    /// </summary>
    public static (HashSet<string>? Ids, VanillaAmmo Ammo) ReadVanilla(string? sptDataDir)
    {
        if (sptDataDir == null) return (null, VanillaAmmo.Empty);
        var p = System.IO.Path.Combine(sptDataDir, "database", "templates", "items.json");
        if (!File.Exists(p)) return (null, VanillaAmmo.Empty);
        using var fs = File.OpenRead(p);
        using var doc = JsonDocument.Parse(fs);
        var ids = new HashSet<string>();
        var byId = new Dictionary<string, int>(StringComparer.Ordinal);
        var byCal = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var o in doc.RootElement.EnumerateObject())
        {
            var id = o.Name.ToLowerInvariant();
            ids.Add(id);
            var v = o.Value;
            if (v.ValueKind != JsonValueKind.Object || !v.TryGetProperty("_parent", out var par) || par.ValueKind != JsonValueKind.String || par.GetString() != AmmoBase) continue;
            if (!v.TryGetProperty("_props", out var props) || props.ValueKind != JsonValueKind.Object) continue;
            if (!props.TryGetProperty("StackMaxSize", out var st) || st.ValueKind != JsonValueKind.Number || !st.TryGetInt32(out var n) || n <= 0) continue;
            byId[id] = n;
            if (props.TryGetProperty("Caliber", out var cal) && cal.ValueKind == JsonValueKind.String && cal.GetString() is { Length: > 0 } c)
                byCal[c] = Math.Max(byCal.GetValueOrDefault(c), n);
        }
        return (ids, new VanillaAmmo(byId, byCal));
    }

    /// <summary>1.0.5: SPT 원본 customization.json의 외형 id(모드 옷 구분용). 못 읽으면 null(의상 목록 끔).</summary>
    public static HashSet<string>? VanillaCustomizationIds(string? sptDataDir)
    {
        if (sptDataDir == null) return null;
        var p = System.IO.Path.Combine(sptDataDir, "database", "templates", "customization.json");
        if (!File.Exists(p)) return null;
        using var fs = File.OpenRead(p);
        using var doc = JsonDocument.Parse(fs);
        return doc.RootElement.EnumerateObject().Select(o => o.Name.ToLowerInvariant()).ToHashSet();
    }

    /// <summary>1.1.5 의상 레벨: SPT 원본 래그맨 suits.json + customization.json에서 Body·Feet id → 요구 프로필 레벨(가장 낮은 값).
    /// 원본 파일만 읽으므로 모드가 더한 의상은 들어가지 않는다. 못 읽으면 빈 표(의상 레벨 끔과 같음).</summary>
    public static Dictionary<string, int> VanillaSuitLevels(string? sptDataDir)
    {
        var res = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (sptDataDir == null) return res;
        try
        {
            var cp = System.IO.Path.Combine(sptDataDir, "database", "templates", "customization.json");
            var tdir = System.IO.Path.Combine(sptDataDir, "database", "traders");
            if (!File.Exists(cp) || !Directory.Exists(tdir)) return res;
            using var cdoc = JsonDocument.Parse(File.ReadAllBytes(cp));
            foreach (var sp in Directory.GetFiles(tdir, "suits.json", SearchOption.AllDirectories))
            {
                using var sdoc = JsonDocument.Parse(File.ReadAllBytes(sp));
                if (sdoc.RootElement.ValueKind != JsonValueKind.Array) continue;
                foreach (var s in sdoc.RootElement.EnumerateArray())
                {
                    if (!s.TryGetProperty("suiteId", out var sid) || sid.ValueKind != JsonValueKind.String) continue;
                    int lv = s.TryGetProperty("requirements", out var rq) && rq.ValueKind == JsonValueKind.Object
                        && rq.TryGetProperty("profileLevel", out var pl) && pl.ValueKind == JsonValueKind.Number ? Math.Max(0, pl.GetInt32()) : 0;
                    if (!cdoc.RootElement.TryGetProperty(sid.GetString()!, out var suite) || !suite.TryGetProperty("_props", out var pr)) continue;
                    foreach (var part in new[] { "Body", "Feet" })
                        if (pr.TryGetProperty(part, out var pid) && pid.ValueKind == JsonValueKind.String && pid.GetString() is { Length: > 0 } id)
                            res[id] = res.TryGetValue(id, out var old) ? Math.Min(old, lv) : lv;
                }
            }
        }
        catch (Exception) { res.Clear(); }
        return res;
    }

    /// <summary>1.1.5: SPT 원본 래그맨 suits.json에서 (루블 값, 요구 레벨) — 레벨 2 이상·루블로 파는 옷만. 모드 옷 값으로 레벨을 추정할 때 쓴다.</summary>
    public static List<(double Rub, int Level)> VanillaSuitPrices(string? sptDataDir)
    {
        var res = new List<(double, int)>();
        if (sptDataDir == null) return res;
        try
        {
            var tdir = System.IO.Path.Combine(sptDataDir, "database", "traders");
            if (!Directory.Exists(tdir)) return res;
            foreach (var sp in Directory.GetFiles(tdir, "suits.json", SearchOption.AllDirectories))
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(sp));
                if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                foreach (var s in doc.RootElement.EnumerateArray())
                {
                    if (!s.TryGetProperty("requirements", out var rq) || rq.ValueKind != JsonValueKind.Object) continue;
                    int lv = rq.TryGetProperty("profileLevel", out var pl) && pl.ValueKind == JsonValueKind.Number ? pl.GetInt32() : 0;
                    double rub = 0;
                    if (rq.TryGetProperty("itemRequirements", out var ir) && ir.ValueKind == JsonValueKind.Array)
                        foreach (var x in ir.EnumerateArray())
                            if (x.TryGetProperty("_tpl", out var tp) && tp.GetString() == Rouble && x.TryGetProperty("count", out var cn) && cn.ValueKind == JsonValueKind.Number)
                                rub += cn.GetDouble();
                    if (lv >= 2 && rub > 0) res.Add((rub, lv));
                }
            }
        }
        catch (Exception) { res.Clear(); }
        return res;
    }

    public const string Rouble = "5449016a4bdc2d6f028b456f";

    /// <summary>1.1.5: 지금 서버 DB(모드가 넣은 것 포함) 상인 의상 판매 → 판정용 줄. 값은 루블(다른 화폐·아이템은 핸드북 값으로 환산).</summary>
    /// <summary>1.1.9 자동 티어: 아이템 id → 그 아이템을 파는 상인의 가장 낮은 충성도 레벨(물물교환 포함, 모드 상인 포함).
    /// Fence는 레벨이 의미 없어 뺀다. 판매 목록 맨 위 물건(parentId = hideout)만 본다(총 프리셋은 몸통 id).</summary>
    public static Dictionary<string, int> TraderLevels(IEnumerable<Trader> traders)
    {
        var res = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in traders)
        {
            if (t?.Assort is not { } a || a.Items == null || a.LoyalLevelItems == null) continue;
            if (t.Base?.Id.ToString() == FenceId) continue;
            var top = a.Items.Where(i => i.ParentId == "hideout").GroupBy(i => i.Id.ToString()).ToDictionary(g => g.Key, g => g.First().Template.ToString());
            foreach (var (offer, lv) in a.LoyalLevelItems)
                if (lv >= 1 && top.TryGetValue(offer.ToString(), out var tpl))
                    res[tpl] = res.TryGetValue(tpl, out var old) ? Math.Min(old, lv) : lv;
        }
        return res;
    }
    public const string FenceId = "579dc571d53a0658a154fbec";

    public static List<SuitOffer> SuitOffers(IEnumerable<Trader> traders, TemplateTable templates)
    {
        var hb = templates.Handbook.Items.Where(h => h.Price.HasValue).GroupBy(h => h.Id.ToString()).ToDictionary(g => g.Key, g => g.First().Price!.Value);
        var res = new List<SuitOffer>();
        foreach (var t in traders)
            foreach (var s in t.Suits ?? [])
            {
                if (s.Requirements is not { } rq || !templates.Customization.TryGetValue(s.SuiteId, out var suite) || suite.Properties is not { } pr) continue;
                double rub = 0;
                foreach (var ir in rq.ItemRequirements ?? [])
                {
                    var tpl = ir.Tpl.ToString();
                    rub += (ir.Count ?? 0) * (tpl == Rouble ? 1 : hb.GetValueOrDefault(tpl));
                }
                bool unlock = (rq.AchievementRequirements?.Count ?? 0) > 0 || (rq.QuestRequirements?.Count ?? 0) > 0;
                int lv = (int)Math.Max(0, rq.ProfileLevel ?? 0);
                foreach (var part in new[] { pr.Body, pr.Feet })
                    if (part is { } p) res.Add(new SuitOffer(p.ToString(), lv, rub, unlock));
            }
        return res;
    }

    private static readonly Dictionary<string, string> CurrencyKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MONEY_ROUBLES"] = Rouble, ["MONEY_EUROS"] = "569668774bdc2da2298b4568", ["MONEY_DOLLARS"] = "5696686a4bdc2da3298b456a",
        ["RUB"] = Rouble, ["EUR"] = "569668774bdc2da2298b4568", ["USD"] = "5696686a4bdc2da3298b456a"
    };

    /// <summary>
    /// 1.1.5: WTT 형식 모드 의상 원본 설정(&lt;모드&gt;/db/CustomClothing/**/*.json: topId·bottomId·profileLevel·price·currencyId·achievementRequirements·questRequirements).
    /// 서버 DB의 판매 조건은 다른 모드(옷 잠금 풀기 등)가 덮어쓸 수 있어, 모드 제작자가 정한 조건을 함께 본다. 읽지 못한 파일은 건너뛴다.
    /// </summary>
    public static List<SuitOffer> WttSuitOffers(string? modsDir, IReadOnlyDictionary<string, double> handbook)
    {
        var res = new List<SuitOffer>();
        if (modsDir == null || !Directory.Exists(modsDir)) return res;
        foreach (var mod in Directory.GetDirectories(modsDir))
        {
            var dir = System.IO.Path.Combine(mod, "db", "CustomClothing");
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(f), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                    foreach (var e in doc.RootElement.EnumerateArray())
                    {
                        if (e.ValueKind != JsonValueKind.Object) continue;
                        static int Count(JsonElement o, string k) => o.TryGetProperty(k, out var a) && a.ValueKind == JsonValueKind.Array ? a.GetArrayLength() : 0;
                        int lv = e.TryGetProperty("profileLevel", out var pl) && pl.ValueKind == JsonValueKind.Number ? (int)Math.Max(0, pl.GetDouble()) : 0;
                        double price = e.TryGetProperty("price", out var pr) && pr.ValueKind == JsonValueKind.Number ? pr.GetDouble() : 0;
                        var cur = e.TryGetProperty("currencyId", out var cu) && cu.ValueKind == JsonValueKind.String ? cu.GetString() ?? Rouble : Rouble;
                        if (CurrencyKeys.TryGetValue(cur, out var tpl)) cur = tpl;
                        double rub = price * (cur == Rouble ? 1 : handbook.GetValueOrDefault(cur));
                        bool unlock = Count(e, "achievementRequirements") > 0 || Count(e, "questRequirements") > 0;
                        foreach (var key in new[] { "topId", "bottomId" })
                            if (e.TryGetProperty(key, out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: 24 } pid)
                                res.Add(new SuitOffer(pid, lv, rub, unlock));
                    }
                }
                catch (Exception) { /* 형식이 다른 파일은 건너뜀 */ }
            }
        }
        return res;
    }

    public static GearItems Build(TemplateTable templates, BotTable bots, HashSet<string>? vanilla, string? modsDir = null,
        IEnumerable<(string Item, IEnumerable<string> Parts)>? defaultPresets = null, HashSet<string>? vanillaCustomization = null,
        IReadOnlyDictionary<string, int>? suitLevels = null, IEnumerable<SuitOffer>? suitOffers = null, IReadOnlyList<(double Rub, int Level)>? vanillaSuitPrices = null,
        IReadOnlyDictionary<string, int>? traderLevels = null)
    {
        var tpls = templates.Items;
        var prices = templates.Prices;
        // 2.0.0 #209: 게임이 이름에 '!!!DO NOT USE!!!'를 붙여 막아 둔 아이템(40x46 M716 연막탄, 23x75 Cheremukha-7M, AXMC 10발 탄창 등)은 봇 후보에서 뺀다.
        // 내부 이름(_name)에는 표시가 없어 영어 이름표로 본다. 이름표를 못 읽으면 거르지 않는다.
        Dictionary<string, string>? enNames = null;
        try { enNames = GearRuntime.Locale?.Invoke("en"); } catch { enNames = null; }
        bool DoNotUse(string id) => enNames != null && enNames.TryGetValue(id + " Name", out var en) && DoNotUseName.IsMatch(en);
        var hb = templates.Handbook.Items.Where(h => h.Price.HasValue).GroupBy(h => h.Id.ToString()).ToDictionary(g => g.Key, g => g.First().Price!.Value);
        double PriceOf(string id) => prices.TryGetValue(new MongoId(id), out var pp) ? pp : hb.GetValueOrDefault(id);
        var hbCat = templates.Handbook.Items.GroupBy(h => h.Id.ToString()).ToDictionary(g => g.Key, g => g.First().ParentId.ToString());
        // 총은 몸통만의 가격이 매우 낮다(SCAR-H 2만대 → 자동 T1). 기본 조립(기본 프리셋) 부품 가격을 모두 더한 값을 쓴다.
        var assembled = new Dictionary<string, double>(StringComparer.Ordinal);
        if (defaultPresets != null)
            foreach (var (item, parts) in defaultPresets)
            {
                double sum = 0;
                foreach (var part in parts) sum += PriceOf(part);
                if (sum > assembled.GetValueOrDefault(item)) assembled[item] = sum;
            }
        var parent = tpls.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value.Parent.ToString());
        bool IsA(string id, string baseId)
        {
            for (int i = 0; i < 20 && !string.IsNullOrEmpty(id); i++)
            {
                if (id == baseId) return true;
                if (!parent.TryGetValue(id, out var p) || p == id) return false;
                id = p;
            }
            return false;
        }
        var info = new Dictionary<string, ItemInfo>();
        // 1.0.5 의상: 원본에 없는 상의·하의도 같은 한 번의 폴더 검색에서 출처를 찾는다.
        var custom = (templates.Customization ?? new()).Where(kv => kv.Value?.Properties?.BodyPart is "Body" or "Feet")
            .Select(kv => (Id: kv.Key.ToString().ToLowerInvariant(), Part: kv.Value.Properties.BodyPart, Sides: (IEnumerable<string>?)kv.Value.Properties.Side)).ToList();
        var modCustom = vanillaCustomization == null ? [] : custom.Where(c => !vanillaCustomization.Contains(c.Id)).Select(c => c.Id).ToList();
        var sources = GearItemSource.Scan(modsDir, tpls.Keys.Select(k=>k.ToString()).Where(id=>vanilla != null && !vanilla.Contains(id)).Concat(modCustom).ToHashSet());
        var positions = new Dictionary<string,HashSet<string>>();
        foreach (var t in tpls.Values)
            if (t.Properties?.Slots != null)
                foreach (var slot in t.Properties.Slots)
                    if (slot.Name != null && slot.Properties?.Filters != null)
                        foreach (var filter in slot.Properties.Filters)
                            if (filter.Filter != null)
                                foreach (var plate in filter.Filter)
                                {
                                    var id = plate.ToString();
                                    if(!PlateBases.Any(b=>IsA(id,b)))continue;
                                    if (!positions.TryGetValue(id,out var pos)) positions[id] = pos = [];
                                    pos.Add(slot.Name.ToLowerInvariant());
                                }
        foreach (var (mid, t) in tpls)
        {
            var id = mid.ToString();
            var pr = t.Properties;
            var plateSlots = pr?.Slots?.Any(s => s.Name != null && PlateSlotNames.Contains(s.Name.ToLowerInvariant())) ?? false;
            var cls = GearCatalog.Classify(b=>IsA(id,b), plateSlots || (pr?.ArmorClass ?? 0) > 0, pr?.Caliber ?? pr?.AmmoCaliber ?? "");
            // 1.2.1(외부 제보): EFT 클래스는 SAG AK-545·ADAR·TX-15·VPO-136·VPO-209를 돌격소총, AS VAL을 카빈으로 둔다.
            // 사람이 보는 분류는 상점(핸드북)이므로 돌격소총·카빈 둘 사이에서는 핸드북을 따른다(핸드북 없는 모드 총은 클래스 그대로).
            if (cls.Slot is "ar" or "carbine" && hbCat.TryGetValue(id, out var hc) && GearCatalog.HandbookGunKind(hc) is { } hk)
                cls = cls with { Slot = hk };
            double price = prices.TryGetValue(mid, out var p) ? p : hb.GetValueOrDefault(id);
            if (assembled.TryGetValue(id, out var full) && full > price) price = full;
            info[id] = new ItemInfo(price, pr?.ArmorClass ?? 0, pr?.PenetrationPower ?? 0, (pr?.QuestItem ?? false) || QuestBases.Any(b => IsA(id, b)),
                vanilla != null && !vanilla.Contains(id),
                Thermal: IsA(id, ThermalBase) || (parent.GetValueOrDefault(id) == SpecialScope && ThermalName.IsMatch(t.Name ?? "")), LongScope: LongScopeBases.Any(b => IsA(id, b)), Weapon: IsA(id, WeaponBase),
                Plate: PlateBases.Any(b => IsA(id, b)),
                PlateSlots: plateSlots,
                MaxDurability: pr?.MaxDurability ?? 0, Cat: cls.Cat,
                RequiredSlots: RequiredOf(pr?.Slots))
            {
                Section = cls.Section, Slot = cls.Slot, EquipmentSlots = cls.Slots,
                PlatePositions = positions.TryGetValue(id,out var pos) ? pos.Order(StringComparer.Ordinal).ToArray() : [],
                Source = GearItemSource.Resolve(id,vanilla,sources), Name = t.Name,
                Caliber = pr?.Caliber ?? pr?.AmmoCaliber ?? "",
                DefAmmo = pr?.DefAmmo?.ToString() ?? "",
                GunAmmo = GunAmmoOf(pr, tpls),
                Twin = TwinKey(pr, cls.Slots, tpls),
                TraderLevel = traderLevels?.GetValueOrDefault(id) ?? 0,
                Rounds = cls.Section == "parts" && cls.Slot == "magazine" ? (int)(pr?.Cartridges?.FirstOrDefault()?.MaxCount ?? 0) : 0,
                // 1.1.5(1차 하네스): 수류탄·지뢰 파편 템플릿(shrapnel_F1 등)은 구경이 9x18PM인 '탄'이라 저티어 9x18 탄으로 뽑혔다. 실제 탄이 아니므로 뺀다.
                // KS-23 Shrapnel-10/25(patron_23x75_shrapnel_*)는 진짜 탄이라 이름이 shrapnel로 '시작'하는 것만 뺀다.
                // 2.0.0 외부 제보 #209: 거치 무기(StationaryWeapon — AGS-30·NSV 우툐스·PKTM)는 무기 클래스 표에 없어 'special' 주무기로 떨어져
                // 봇이 AGS를 들고 나왔다(상점 가격 0이라 자동 티어 '가격 모름' 가운데 구간). 맵에 박힌 거치대 전용이라 봇 장비 후보에서 아예 뺀다.
                Available = string.Equals(t.Type, "Item", StringComparison.OrdinalIgnoreCase)
                            && !(t.Name ?? "").StartsWith("shrapnel", StringComparison.OrdinalIgnoreCase)
                            && !IsA(id, StationaryWeaponBase)
                            && !DoNotUse(id)
            };
        }
        var pools = new List<(string, string)>();
        foreach (var (_, bt) in bots.Types)
        {
            var inv = bt?.BotInventory;
            if (inv == null) continue;
            if (inv.Equipment != null)
                foreach (var (slot, pool) in inv.Equipment)
                    if (pool != null) pools.AddRange(pool.Keys.Select(k => (slot.ToString(), k.ToString())));
            if (inv.Mods != null)
                foreach (var (_, slots) in inv.Mods)
                    if (slots != null)
                        foreach (var (_, set) in slots)
                            if (set != null) pools.AddRange(set.Select(k => ("mods", k.ToString())));
        }
        // 장비 칸은 기존 봇 목록 그대로 가격 7등분한다. 목록 밖 아이템·탄약·부품은 같은 분류로 보충한다.
        foreach (var (id,i) in info.Where(kv=>kv.Value.Available))
        {
            pools.Add((i.Section + "/" + i.Slot,id));
        }
        // 봇 원본 목록에 없던 무기/장비를 직접 추가할 때 필요한 호환 부품 그래프도 시작 때 한 번 만든다.
        var compatibility = new Dictionary<string,IReadOnlyDictionary<string,string[]>>();
        foreach(var(mid,t) in tpls)
        {
            if(t.Properties?.Slots == null)continue;
            var parentId=mid.ToString();
            var slots=new Dictionary<string,string[]>();
            foreach(var slot in t.Properties.Slots)
            {
                if(string.IsNullOrEmpty(slot.Name)||slot.Properties?.Filters==null)continue;
                var filters=slot.Properties.Filters.SelectMany(f=>f.Filter??[]).Select(m=>m.ToString()).ToHashSet();
                // 대부분 필터는 실제 ID다. 부모 클래스 필터만 실제 자식 아이템으로 펼친다(탐색 최대 20단계).
                var exact=filters.Where(id=>info.TryGetValue(id,out var i)&&i.Available).ToHashSet();
                var bases=filters.Where(id=>info.TryGetValue(id,out var i)&&!i.Available).ToArray();
                if(bases.Length>0)
                    exact.UnionWith(info.Where(kv=>kv.Value.Available&&bases.Any(b=>IsA(kv.Key,b))).Select(kv=>kv.Key));
                exact.Remove(parentId);
                slots[slot.Name]=exact.Order(StringComparer.Ordinal).ToArray();
            }
            if(slots.Count>0)compatibility[parentId]=slots;
        }
        var donors = BuildDonors(bots.Types.Where(kv => kv.Value?.BotInventory?.Mods != null).Select(kv => (kv.Key,
            (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string[]>>)kv.Value!.BotInventory!.Mods!.Where(m => m.Value != null).ToDictionary(m => m.Key.ToString(),
                m => (IReadOnlyDictionary<string, string[]>)m.Value.Where(s => s.Value != null).ToDictionary(s => s.Key, s => s.Value.Select(x => x.ToString()).ToArray())))));
        var clothing = GearClothing.Build(custom, vanillaCustomization, sources);
        return new GearItems(info, pools,compatibility) { Clothing = clothing, DonorMods = donors, ClothingLevel = suitLevels ?? new Dictionary<string, int>(),
            ModClothRules = suitOffers == null ? new Dictionary<string, ModClothRule>()
                : GearClothing.ModRules(clothing, suitOffers.Concat(WttSuitOffers(modsDir, hb)), vanillaSuitPrices ?? []) };
    }

    private static readonly HashSet<string> PmcTypes = new(StringComparer.OrdinalIgnoreCase) { "usec", "bear", "pmcUSEC", "pmcBEAR" };

    /// <summary>1.0.9: 봇 종류별 부품 표를 부모 id 하나의 표로 합친다. PMC(USEC·BEAR) 표에 있는 부모는 PMC 표끼리만 합치고(실제 게임 자료라 조합이 자연스럽다),
    /// PMC 표에 없는 부모만 나머지 봇 표를 합친다.</summary>
    public static Dictionary<string, IReadOnlyDictionary<string, string[]>> BuildDonors(
        IEnumerable<(string Type, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string[]>> Mods)> tables)
    {
        var list = tables.ToList();
        var pmc = Merge(list.Where(t => PmcTypes.Contains(t.Type)));
        var rest = Merge(list.Where(t => !PmcTypes.Contains(t.Type)));
        foreach (var (parent, slots) in rest) pmc.TryAdd(parent, slots);
        return pmc.ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<string, string[]>)kv.Value.ToDictionary(s => s.Key, s => s.Value.Order(StringComparer.Ordinal).ToArray()));
    }

    private static Dictionary<string, Dictionary<string, HashSet<string>>> Merge(
        IEnumerable<(string Type, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string[]>> Mods)> tables)
    {
        var d = new Dictionary<string, Dictionary<string, HashSet<string>>>(StringComparer.Ordinal);
        foreach (var (_, mods) in tables)
            foreach (var (parent, slots) in mods)
            {
                if (!d.TryGetValue(parent, out var cur)) d[parent] = cur = new Dictionary<string, HashSet<string>>();
                foreach (var (slot, ids) in slots)
                {
                    if (!cur.TryGetValue(slot, out var set)) cur[slot] = set = new HashSet<string>(StringComparer.Ordinal);
                    set.UnionWith(ids);
                }
            }
        return d;
    }

    private static readonly string[] TwinSlots = ["Headwear", "ArmorVest", "TacticalVest", "FaceCover"];

    /// <summary>
    /// 2.0.0 #176 방호 지문: 장비 칸·방호 등급·최대 내구도·재질·무게·칸 크기. 무늬만 다른 모드 방어구(예: 쿠튀리에 LShZ EMR 여름)가 바닐라와 같은 값이 된다.
    /// 5.0 방탄복은 자체 등급이 0이고 판에 등급이 있어 기본 판 중 가장 높은 등급을 쓴다. 방호 칸이 아니거나 등급이 없으면 빈 값.
    /// </summary>
    public static string TwinKey(TemplateItemProperties? pr, string[] slots, IReadOnlyDictionary<MongoId, TemplateItem> tpls)
    {
        if (pr == null || !slots.Any(TwinSlots.Contains)) return "";
        int ac = pr.ArmorClass ?? 0;
        if (ac <= 0 && pr.Slots != null)
            foreach (var f in pr.Slots.SelectMany(sl => sl.Properties?.Filters ?? []))
                if (f.Plate is { } plate && tpls.TryGetValue(plate, out var pt)) ac = Math.Max(ac, pt.Properties?.ArmorClass ?? 0);
        if (ac <= 0) return "";
        return FormattableString.Invariant($"{string.Join(",", slots.Order(StringComparer.Ordinal))}|{ac}|{pr.MaxDurability ?? 0:0.##}|{pr.ArmorMaterial}|{pr.Weight:0.00}|{pr.Width}x{pr.Height}");
    }

    /// <summary>필수 부품 칸 이름(소문자). 없으면 null(대부분 아이템).</summary>
    private static IReadOnlySet<string>? RequiredOf(IEnumerable<Slot>? slots)
    {
        if (slots == null) return null;
        HashSet<string>? set = null;
        foreach (var s in slots)
            if (s?.Required == true && !string.IsNullOrEmpty(s.Name)) (set ??= new(StringComparer.Ordinal)).Add(s.Name.ToLowerInvariant());
        return set;
    }

    /// <summary>총이 받는 탄: 첫 약실의 첫 목록, 약실이 없으면(리볼버 등) 첫 탄창의 목록 — SPT BotWeaponGenerator.GetCompatibleCartridgesFromWeaponTemplate과 같은 순서.</summary>
    private static IReadOnlySet<string>? GunAmmoOf(TemplateItemProperties? pr, IReadOnlyDictionary<MongoId, TemplateItem> tpls)
    {
        if (string.IsNullOrEmpty(pr?.AmmoCaliber)) return null;
        var list = pr.Chambers?.FirstOrDefault()?.Properties?.Filters?.FirstOrDefault()?.Filter;
        if (list == null)
        {
            var mag = pr.Slots?.FirstOrDefault(s => s.Name == "mod_magazine")?.Properties?.Filters?.FirstOrDefault()?.Filter;
            if (mag is not { Count: > 0 } || !tpls.TryGetValue(mag.First(), out var m)) return null;
            list = m.Properties?.Slots?.FirstOrDefault()?.Properties?.Filters?.FirstOrDefault()?.Filter ?? m.Properties?.Cartridges?.FirstOrDefault()?.Properties?.Filters?.FirstOrDefault()?.Filter;
        }
        return list?.Select(k => k.ToString()).ToHashSet(StringComparer.Ordinal);
    }

    public static int[] ExpTable(GlobalTable globals) =>
        globals.Configuration.Exp.Level.ExperienceTable.Select(e => e.Experience).ToArray();
}
