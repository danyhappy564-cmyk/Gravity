using System.Text.Json;
using System.Text.Json.Nodes;
using Gravity.Core;
using Gravity.Gear;
using Gravity.Shared;
using Gravity.Web;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace Gravity.AppleTree;

/// <summary>
/// 게임 안 AppleTree 창(F12에서 여는 창)이 쓰는 자료와 저장. 웹과 같은 설정을 읽고 같은 자리에 쓴다.
/// 창은 고르고 입히는 일만 한다(부착물·탄약 고치기는 웹).
/// 답은 늘 200 + {ok, code}로 준다 — SPT 클라 통신은 200이 아니면 세 번 다시 보내고 빨간 글을 남긴다.
/// </summary>
public static class GameWindow
{
    public const string NewId = "@";   // 아직 세트가 아닌 게임 프리셋을 가리키는 자리 이름(저장할 때 진짜 id로 바뀜)
    internal const int MaxSets = LoadoutConfig.MaxSets;
    internal static readonly string[] Tiers = ["any", "0", "1", "2", "3", "4", "5", "6"];

    /// <summary>창의 칸 순서(8×2 또는 4×4). Body·Feet는 옷, Belt는 완장 자리에 든 벨트.</summary>
    internal static readonly (string K, string Ko, string En)[] Slots =
    [
        ("FirstPrimaryWeapon", "주무기", "Primary"), ("SecondPrimaryWeapon", "보조무기", "Secondary"), ("Holster", "권총", "Pistol"), ("Scabbard", "근접무기", "Melee"),
        ("Headwear", "헬멧", "Helmet"), ("FaceCover", "마스크", "Mask"), ("Earpiece", "헤드셋", "Headset"), ("Eyewear", "안경", "Eyewear"),
        ("ArmorVest", "방탄복", "Armor"), ("TacticalVest", "조끼", "Rig"), ("Backpack", "가방", "Backpack"), ("Pockets", "주머니", "Pockets"),
        ("Body", "상의", "Top"), ("Feet", "하의", "Pants"), ("ArmBand", "완장", "Armband"), ("Belt", "벨트", "Belt"),
    ];

    /// <summary>봇 묶음과 이름 — 웹 index.html의 ROLE_GROUPS와 같아야 한다(시험이 대조). Season Backport의 새 봇은 그 모드가 있을 때만(웹 SEASON.bots와 같은 이름).</summary>
    internal static (string Ko, string En, (string Id, string Ko, string En)[] Bots)[] Groups => !SeasonBackport.Installed ? Known :
    [
        .. Known.Select(g => g.En switch
        {
            "BOSSES" => (g.Ko, g.En, [.. g.Bots, (SeasonBackport.GearIds[0], "포보디르", "Povadyr")]),
            "FOLLOWERS" => (g.Ko, g.En, [.. g.Bots, (SeasonBackport.GearIds[1], "포보디르 부하", "Povadyr guards"), (SeasonBackport.GearIds[2], "포보디르 환영", "Povadyr phantoms")]),
            _ => g,
        }),
    ];
    private static readonly (string Ko, string En, (string Id, string Ko, string En)[] Bots)[] Known =
    [
        ("PMC", "PMC", [("usec", "USEC", "USEC"), ("bear", "BEAR", "BEAR")]),
        ("스캐브", "SCAVS", [("scav", "일반 스캐브", "Scav"), ("marksman", "저격 스캐브", "Sniper scav"), ("pscav", "플레이어 스캐브", "Player scav")]),
        ("보스", "BOSSES", [("boss_reshala", "르샬라", "Reshala"), ("boss_shturman", "슈트르만", "Shturman"), ("boss_tagilla", "타길라", "Tagilla"), ("boss_glukhar", "글루하", "Glukhar"),
            ("boss_sanitar", "세니타", "Sanitar"), ("boss_killa", "킬라", "Killa"), ("boss_kaban", "카반", "Kaban"), ("boss_kollontay", "콜론타이", "Kollontay"),
            ("boss_zryachiy", "즈랴치", "Zryachiy"), ("boss_partisan", "파르티잔", "Partisan")]),
        ("군즈", "GOONS", [("boss_knight", "나이트", "Knight"), ("boss_bigpipe", "빅 파이프", "Big Pipe"), ("boss_birdeye", "버드아이", "Birdeye")]),
        ("호위", "FOLLOWERS", [("f_reshala", "르샬라 호위", "Reshala guards"), ("f_glukhar", "글루하 호위", "Glukhar guards"), ("f_sanitar", "세니타 호위", "Sanitar guards"),
            ("f_shturman", "슈트르만 호위", "Shturman guards"), ("f_kaban", "카반 호위", "Kaban guards"), ("f_kollontay", "콜론타이 호위", "Kollontay guards")]),
        ("컬티스트", "CULTISTS", [("cult_priest", "컬티스트 사제", "Cultist priest"), ("cult_warrior", "컬티스트 전사", "Cultist warrior"), ("f_zryachiy", "즈랴치 컬티스트", "Zryachiy cultists"),
            ("cult_predvestnik", "선구자 (이벤트)", "Harbinger (event)"), ("cult_prizrak", "유령 (이벤트)", "Ghost (event)"), ("cult_oni", "오니 (이벤트)", "Oni (event)")]),
        ("특수", "SPECIAL", [("raider", "레이더", "Raiders"), ("rogue", "로그", "Rogues"), ("bloodhound", "블러드하운드", "Bloodhounds")]),
        ("팩션", "FACTIONS", [("ruaf", "RUAF", "RUAF"), ("untar", "UNTAR", "UNTAR"), ("blackdiv", "블랙 디비전", "Black Division"), ("wedge", "웨지", "Wedge")]),
    ];

    /* ---------- 화면 자료 ---------- */

    /// <summary>창을 못 쓰는 이유: locked(다른 장비 모드) · gear(장비 기능 꺼짐) · off(AppleTree 꺼짐, 창에서 켤 수 있음) · login(다른 PC, 웹 관리자 로그인 필요) · 빈 글.</summary>
    internal static string Block(bool locked, bool gearOn, bool on, bool canWrite) =>
        locked ? "locked" : !gearOn ? "gear" : !canWrite ? "login" : !on ? "off" : "";

    /// <summary>첫 화면: 세트 목록, 내 게임 장비 프리셋, 봇 묶음, 배치.</summary>
    internal static JsonObject View(JsonNode? state, long rev, string block, SptProfile? me, IReadOnlyCollection<string> roles, Func<string, bool> wears, bool belts)
    {
        var at = state?["appletree"] as JsonObject;
        var sets = SetsOf(at).ToList();
        var byBuild = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in sets) if (S(s["source"]) is { } src && src.StartsWith("build:", StringComparison.Ordinal)) byBuild.TryAdd(src[6..], S(s["id"])!);
        var place = new JsonObject();
        foreach (var g in Groups)
            foreach (var b in g.Bots)
            {
                if (at?["place"]?[b.Id] is not JsonObject) continue;
                var tiers = new JsonObject();
                foreach (var t in Tiers) if (Cell(at, b.Id, t) is { Count: > 0 } c) tiers[t] = Parts(c);
                if (tiers.Count > 0) place[b.Id] = tiers;
            }
        return new JsonObject
        {
            ["ok"] = true, ["rev"] = rev, ["block"] = block, ["belts"] = belts,
            ["sets"] = Arr(sets.Select(s => new JsonObject { ["id"] = S(s["id"]), ["name"] = S(s["name"]) ?? S(s["id"]), ["from"] = From(S(s["source"])) })),
            ["mine"] = Arr((me?.UserBuildData?.EquipmentBuilds ?? []).Select(b => new JsonObject
            {
                ["id"] = b.Id.ToString(), ["name"] = b.Name ?? b.Id.ToString(), ["set"] = byBuild.GetValueOrDefault(b.Id.ToString()),
            })),
            ["groups"] = Arr(Groups.Select(g => (g, bots: g.Bots.Where(b => roles.Count == 0 || roles.Contains(b.Id)).ToList())).Where(x => x.bots.Count > 0).Select(x => new JsonObject
            {
                ["ko"] = x.g.Ko, ["en"] = x.g.En,
                ["bots"] = Arr(x.bots.Select(b => new JsonObject { ["id"] = b.Id, ["ko"] = b.Ko, ["en"] = b.En, ["on"] = wears(b.Id) })),
            })),
            ["place"] = place,
        };
    }

    private static string From(string? source) =>
        source is null ? "web" : source.StartsWith("build:", StringComparison.Ordinal) || source.StartsWith("tag:", StringComparison.Ordinal) ? "game"
        : source.StartsWith("pack:", StringComparison.Ordinal) ? "pack" : source == "preview" ? "preview" : "web";

    internal static List<PlacePart>? Cell(JsonObject? at, string role, string tier)
    {
        if (at?["place"]?[role]?[tier] is not JsonObject c) return null;
        var l = new List<(string, double)>();
        foreach (var e in c["sets"] as JsonArray ?? []) if (e is JsonObject o && S(o["id"]) is { Length: > 0 } id) l.Add((id, LoadoutConfig.Num(o["w"], 1)));
        return PlaceShare.Read(LoadoutConfig.Num(c["share"], 0), l);
    }

    private static JsonArray Parts(IEnumerable<PlacePart> c) => Arr(c.Select(x => new JsonObject { ["id"] = x.Id, ["p"] = x.P }));

    /// <summary>세트 하나(또는 아직 세트가 아닌 게임 프리셋)의 16칸. want = 사진 저장소에 묻기(키 → {hash,state,f,v,base}).</summary>
    internal static JsonObject Detail(JsonObject set, JsonObject? mineClothes, Func<string, ItemBrief?> brief, Func<string, (string Ko, string En)?> cloth,
        Func<string, IReadOnlyList<(int H, int V)>> grids, Func<string, bool> isBelt, Func<JsonArray, JsonObject?> want)
    {
        var trees = new JsonArray();
        var outSlots = new JsonArray();
        var setSlots = set["slots"] as JsonObject;
        var setCloth = set["clothes"] as JsonObject;
        foreach (var (k, ko, en) in Slots)
        {
            var o = new JsonObject { ["k"] = k, ["ko"] = ko, ["en"] = en };
            outSlots.Add(o);
            if (k is "Body" or "Feet")
            {
                var f = k == "Body" ? "body" : "feet";
                Cloth(o, "set", S(setCloth?[f])); Cloth(o, "own", S(mineClothes?[f]));
                continue;
            }
            var v = setSlots?[k == "Belt" ? "ArmBand" : k];
            var items = (v as JsonObject)?["items"] as JsonArray;
            var root = items?.OfType<JsonObject>().FirstOrDefault();
            var tpl = S(root?["_tpl"]);
            if (tpl is null)
            {
                o["mode"] = S(v) == "empty" ? "empty" : "gravity";
                if (k == "Belt") o["mode"] = "empty";   // 완장 자리 하나를 나눠 보이므로 "Gravity가 고름"은 완장 칸에만 적는다
                continue;
            }
            // 완장 자리에 벨트가 들었으면 벨트 칸에, 아니면 완장 칸에만 보인다
            if (k is ("ArmBand" or "Belt") && isBelt(tpl) != (k == "Belt")) { o["mode"] = "empty"; continue; }
            o["mode"] = "fixed";
            var all = items!.OfType<JsonObject>().ToList();
            var b = brief(tpl);
            o["name"] = Name(b?.Ko ?? tpl, b?.En ?? tpl);
            if ((v as JsonObject)?["alt"] is JsonArray { Count: > 0 } alt) o["alts"] = alt.Count;
            if (LoadoutPick.WeaponSlots.Contains(k))
            {
                var ammo = all.Where(i => LoadoutPick.IsAmmoSlot(S(i["slotId"]))).Select(i => S(i["_tpl"])).OfType<string>().Distinct().Select(brief).OfType<ItemBrief>().ToList();
                if (ammo.Count > 0) o["ammo"] = Name(string.Join(", ", ammo.Select(x => x.Ko)), string.Join(", ", ammo.Select(x => x.En)));
                o["parts"] = all.Skip(1).Count(i => !LoadoutPick.IsAmmoSlot(S(i["slotId"])));
                if (S((v as JsonObject)?["parts"]) == "gravity") o["freeParts"] = true;
            }
            else
            {
                // 방탄 등급: 몸통과 끼운 판·내장판 중 가장 높은 것(안에 든 물건 제외)
                var ac = all.Where(i => i["location"] is null).Select(i => S(i["_tpl"]) is { } t ? brief(t)?.ArmorClass ?? 0 : 0).DefaultIfEmpty(0).Max();
                if (ac > 0 && k is not ("Backpack" or "Pockets" or "Scabbard")) o["ac"] = ac;
                var inside = all.Count(i => i["location"] is not null && S(i["parentId"]) == S(root!["_id"]));
                if (k is "Backpack" or "TacticalVest" or "Pockets" or "Belt") o["inside"] = inside;
                if (k == "Pockets") o["grids"] = new JsonArray(grids(tpl).Take(24).Select(g => (JsonNode)new JsonArray(g.H, g.V)).ToArray());
            }
            trees.Add(new JsonObject { ["k"] = k, ["items"] = items!.DeepClone() });
        }
        var map = trees.Count > 0 ? want(trees) : null;
        foreach (var o in outSlots.OfType<JsonObject>())
        {
            Icon(o, S(o["k"])!);
            foreach (var w in new[] { "set", "own" }) if (o[w] is JsonObject c) Icon(c, S(o["k"]) + ":" + w);
        }
        return new JsonObject { ["ok"] = true, ["name"] = S(set["name"]), ["from"] = From(S(set["source"])), ["bag"] = S(set["bag"]) ?? "set", ["slots"] = outSlots };

        void Cloth(JsonObject o, string which, string? id)
        {
            o["mode"] = "cloth";
            if (id is null) return;
            var n = cloth(id);
            o[which] = new JsonObject { ["id"] = id, ["name"] = Name(n?.Ko ?? id, n?.En ?? id) };
            trees.Add(new JsonObject { ["k"] = S(o["k"]) + ":" + which, ["cloth"] = id });
        }

        // 다 그린 사진이 있으면 그것, 없으면 기본 모양 사진, wait = 게임이 그리는 중
        void Icon(JsonObject o, string key)
        {
            if (map?[key] is not JsonObject m) return;
            var st = S(m["state"]);
            var from = st == "ready" ? m : m["base"] as JsonObject;
            if (S(from?["f"]) is { } f) o["img"] = f + "?v=" + (long)LoadoutConfig.Num(from!["v"], 0);
            if (st == "queued") o["wait"] = true;
        }
    }

    private static JsonObject Name(string ko, string en) => new() { ["ko"] = ko, ["en"] = en };

    /// <summary>같이 못 입는 장비 등 저장 전에 알릴 것 → 사람이 읽는 글(한/영).</summary>
    internal static JsonArray Warnings(IEnumerable<string> problems, Func<string, ItemBrief?> brief)
    {
        var a = new JsonArray();
        foreach (var p in problems.Distinct().Take(6))
        {
            var x = p.Split(':');
            string Ko(string id) => brief(id)?.Ko ?? id; string En(string id) => brief(id)?.En ?? id;
            if (x is ["clash", var c1, var c2]) a.Add(Name($"같이 못 입는 장비: {Ko(c1)} · {Ko(c2)}", $"Cannot be worn together: {En(c1)} · {En(c2)}"));
            else if (x is ["blocked", var b1]) a.Add(Name($"블랙리스트에 있어 이 세트를 못 입습니다: {Ko(b1)}", $"On the blacklist, so this set cannot be worn: {En(b1)}"));
            else if (x is ["missing", var m1]) a.Add(Name($"이 서버에 없는 아이템: {Ko(m1)}", $"Item not on this server: {En(m1)}"));
            else if (x is ["slot", var s1]) a.Add(Name($"이 칸에 맞지 않는 아이템: {Ko(s1)}", $"Item does not fit its slot: {En(s1)}"));
        }
        return a;
    }

    /* ---------- 저장 ---------- */

    /// <summary>
    /// 창의 저장을 설정에 넣는다. key = "set:&lt;세트&gt;" 또는 "build:&lt;게임 프리셋&gt;"(built = 변환한 세트).
    /// how = 이미 이 프리셋으로 만든 세트가 있을 때 "replace"(장비만 바꾸기) 또는 "new"(새 세트로). cells = 바뀐 칸의 최종 내용만.
    /// 틀린 것이 하나라도 있으면 state를 건드리지 않고 이유 코드를 돌려준다.
    /// </summary>
    internal static (string? Error, string? Id) Apply(JsonObject state, string key, string how, JsonObject? built, string? bag, string? cloth, JsonObject? mineClothes, JsonArray? cells)
    {
        var next = state["appletree"]?.DeepClone() as JsonObject ?? new JsonObject { ["on"] = true };
        if (next["sets"] is not JsonArray sets) next["sets"] = sets = new JsonArray();
        if (next["place"] is not JsonObject place) next["place"] = place = new JsonObject();
        JsonObject? set;
        if (key.StartsWith("set:", StringComparison.Ordinal))
        {
            set = SetsOf(next).FirstOrDefault(s => S(s["id"]) == key[4..]);
            if (set is null) return ("gone", null);
        }
        else if (key.StartsWith("build:", StringComparison.Ordinal))
        {
            if (built is null) return ("nobuild", null);
            var same = SetsOf(next).FirstOrDefault(s => S(s["source"]) == key);
            if (same != null && how is not ("replace" or "new")) return ("choose", S(same["id"]));
            if (same != null && how == "replace")
            {
                set = same;
                var old = set["slots"] as JsonObject;
                var fresh = built["slots"]?.DeepClone() as JsonObject ?? new JsonObject();
                // 같은 총이면 웹에서 정한 "부착물은 Gravity가 고름"을 지킨다
                foreach (var k in LoadoutPick.WeaponSlots)
                    if (old?[k] is JsonObject was && fresh[k] is JsonObject now && S(was["parts"]) == "gravity" && S(was["items"]?[0]?["_tpl"]) == S(now["items"]?[0]?["_tpl"])) now["parts"] = "gravity";
                set["slots"] = fresh;
            }
            else
            {
                if (sets.Count >= MaxSets) return ("full", null);
                var name = S(built["name"]) ?? "Preset";
                var used = SetsOf(next).Select(s => S(s["name"])).ToHashSet(StringComparer.Ordinal);
                var nm = name;
                for (int i = 2; used.Contains(nm); i++) nm = $"{name} {i}";
                var ids = SetsOf(next).Select(s => S(s["id"])).ToHashSet(StringComparer.Ordinal);
                var id = BuildImport.IdFor(nm, key);
                for (int i = 2; ids.Contains(id); i++) id = BuildImport.IdFor(nm + "#" + i, key);
                set = new JsonObject { ["id"] = id, ["name"] = nm, ["side"] = "any", ["source"] = key, ["slots"] = built["slots"]?.DeepClone() ?? new JsonObject() };
                sets.Add(set);
            }
        }
        else return ("key", null);

        var sid = S(set["id"])!;
        if (bag is "empty" or "gravity") set["bag"] = bag; else if (bag == "set") set.Remove("bag");
        if (cloth == "gravity") set.Remove("clothes");
        else if (cloth == "own" && mineClothes != null) set["clothes"] = mineClothes.DeepClone();

        var known = SetsOf(next).Select(s => S(s["id"])!).ToHashSet(StringComparer.Ordinal);
        var roles = Groups.SelectMany(g => g.Bots).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var n in cells ?? [])
        {
            var role = S(n?["r"]); var tier = S(n?["t"]);
            if (role is null || !roles.Contains(role) || tier is null || !Tiers.Contains(tier) || n!["l"] is not JsonArray l) return ("cell", null);
            var parts = new List<PlacePart>();
            foreach (var e in l)
            {
                var id = S(e?["id"]); if (id == NewId) id = sid;
                var p = LoadoutConfig.Num(e?["p"], -1);
                if (id is null || p is < 0 or > 100 || parts.Any(x => x.Id == id)) return ("cell", null);
                if (known.Contains(id)) parts.Add(new PlacePart(id, p));
            }
            var total = PlaceShare.Total(parts);
            if (parts.Sum(x => x.P) > 100.5) return ("cell", null);
            if (parts.Count == 0)
            {
                if (place[role] is JsonObject ro) { ro.Remove(tier); if (ro.Count == 0) place.Remove(role); }
                continue;
            }
            if (place[role] is not JsonObject byTier) place[role] = byTier = new JsonObject();
            byTier[tier] = new JsonObject { ["share"] = total, ["sets"] = Arr(parts.Select(x => new JsonObject { ["id"] = x.Id, ["w"] = x.P })) };
        }
        state["appletree"] = next;
        return (null, sid);
    }

    /* ---------- 주소 ---------- */

    /// <summary>addon/appletree/api/game/… : state(GET) · detail(GET key) · on(POST) · save(POST).</summary>
    internal static object Handle(string path, AddonRequest req, IReadOnlyDictionary<MongoId, SptProfile> profiles)
    {
        if (GravityRuntime.Instance is not { } rt) return Fail("notready");
        var me = profiles.GetValueOrDefault(req.Session);
        var state = rt.Store.RawState as JsonObject;
        var gear = GearRuntime.Active();
        var block = Block(rt.Detect.GearLocked, gear != null, AppleTreeInfo.On, req.CanWrite);
        var clothes = me is null ? null : ProfileBuilds.Clothes(profiles, req.Session.ToString());
        switch (path)
        {
            case "game/state":
            {
                var v = View(state, rt.Store.Rev, block, me, GearPreview.Roles(), r => gear?.RoleFor(r).On == true, GearBelts.All(GearRuntime.Items).Any());
                v["used"] = AppleTreeInfo.On; // 꺼 둔 사람에게는 게임 안 단축키가 듣지 않는다
                return v;
            }
            case "game/detail":
            {
                var key = req.Query.GetValueOrDefault("key") ?? "";
                if (Find(state, key, profiles, req.Session) is not { } set) return Fail(key.StartsWith("set:", StringComparison.Ordinal) ? "gone" : "nobuild");
                var allow = state?["appletree"]?["allowClash"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                var belts = GearBelts.All(GearRuntime.Items).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var closet = AppleTreeApi.ClothingSource?.Invoke();
                ItemBrief? Brief(string id) => AppleTreeApi.BriefSource?.Invoke(id);
                var d = Detail(set, clothes, Brief, id => closet?.FirstOrDefault(c => c.Id == id) is { } c ? (c.Ko, c.En) : null, GridsOf, belts.Contains, Want);
                d["key"] = key; d["rev"] = rt.Store.Rev;
                d["warn"] = Warnings(LoadoutCheck.Check(set, allowClash: allow).Problems, Brief);
                return d;
            }
            case "game/on" when req.Method == "POST":
            {
                if (block is not ("off" or "")) return Fail(block);
                var s = Copy(state);
                if (s["addons"] is not JsonObject ad) s["addons"] = ad = new JsonObject();
                ad[AppleTreeInfo.Id] = true;
                if (s["appletree"] is not JsonObject at) s["appletree"] = at = new JsonObject { ["sets"] = new JsonArray(), ["place"] = new JsonObject() };
                at["on"] = true;
                return Save(rt, s, null);
            }
            case "game/save" when req.Method == "POST":
            {
                if (block.Length > 0) return Fail(block);
                var b = req.Body;
                if (LoadoutConfig.Num(b?["rev"], -1) != rt.Store.Rev) return Fail("changed");
                var key = S(b?["key"]) ?? "";
                var s = Copy(state);
                var built = key.StartsWith("build:", StringComparison.Ordinal) ? Find(state, key, profiles, req.Session) : null;
                var (error, id) = Apply(s, key, S(b?["how"]) ?? "", built, S(b?["bag"]), S(b?["cloth"]), clothes, b?["cells"] as JsonArray);
                if (error != null) return Fail(error);
                if (s["appletree"] is JsonObject at) at["on"] = true;
                return Save(rt, s, id);
            }
        }
        return Fail("path");
    }

    private static JsonObject Copy(JsonNode? state) => state?.DeepClone() as JsonObject ?? new JsonObject();

    private static object Save(GravityRuntime rt, JsonObject state, string? id)
    {
        var r = rt.Store.Save(state);
        return r.Ok ? new { ok = true, id, rev = rt.Store.Rev } : new { ok = false, code = "save", error = r.Error };
    }

    private static object Fail(string code) => new { ok = false, code };

    /// <summary>key로 세트 찾기. 게임 프리셋은 창을 연 사람의 것만.</summary>
    private static JsonObject? Find(JsonNode? state, string key, IReadOnlyDictionary<MongoId, SptProfile> profiles, MongoId session) =>
        key.StartsWith("set:", StringComparison.Ordinal) ? SetsOf(state?["appletree"] as JsonObject).FirstOrDefault(s => S(s["id"]) == key[4..])
        : key.StartsWith("build:", StringComparison.Ordinal) ? ProfileBuilds.Import(profiles, session.ToString(), key[6..], null) : null;

    private static JsonObject? Want(JsonArray trees) =>
        IconStore.Current is { } st ? JsonSerializer.SerializeToNode(st.Want(trees), GravityWeb.JsonOptions)?["map"] as JsonObject : null;

    /// <summary>주머니 칸 모양(가로, 세로) 목록.</summary>
    private static IReadOnlyList<(int H, int V)> GridsOf(string tpl) =>
        AppleTreeApi.TemplatesSource?.Invoke()?.Get(tpl) is { } n ? n.Grids.Select(g => (g.H, g.V)).ToList() : [];

    private static IEnumerable<JsonObject> SetsOf(JsonObject? at) => (at?["sets"] as JsonArray ?? []).OfType<JsonObject>().Where(s => S(s["id"]) is { Length: > 0 });
    private static JsonArray Arr(IEnumerable<JsonObject> l) => new(l.Select(x => (JsonNode)x).ToArray());
    private static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
