using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Gravity.Gear;

/// <summary>
/// AppleTree 세트의 격자 안 물건(조끼·가방·완장 벨트 등 격자 있는 모든 칸)을 저장한 칸 위치 그대로 봇에게 넣는다.
/// 칸 이름·부모 id를 박지 않는다 — 세트 칸 뿌리에 위치(Loc) 있는 자식이 있으면 어느 칸이든 같은 길(Pack 'n' Strap 벨트 포함).
/// 규칙: 봇이 그 칸에 세트와 같은 물건을 입었을 때만. 그 물건의 격자 안 봇 물건(자식까지)을 지우고 세트 물건을 새 id로 넣는다.
/// 격자가 없거나 밖으로 나가거나 겹치거나 그 칸이 받지 않는 물건이면 그 물건만 버린다(봇은 정상 생성).
/// </summary>
public static class LoadoutGrid
{
    private const int MaxDepth = 12;

    /// <param name="size">tpl → (가로, 세로) 칸 수. 모르면 1×1.</param>
    /// <param name="grid">(그릇 tpl, 격자 이름) → (가로 칸 수 CellsH, 세로 칸 수 CellsV). 없는 격자면 null.</param>
    /// <param name="accepts">(그릇 tpl, 격자 이름, 물건 tpl) → 그 칸이 받는가. 안 주면 다 받는다.</param>
    public static (int Placed, int Dropped) Place(LoadoutSet set, List<Item> botItems, string equipmentId,
        Func<string, (int W, int H)?> size, Func<string, string, (int H, int V)?> grid, Func<MongoId> newId,
        Func<string, bool>? isMag = null, Func<string, IReadOnlyList<(string Name, int H, int V)>>? grids = null,
        Func<string, bool>? isAmmo = null, Func<string, string, string, bool>? accepts = null)
    {
        int placed = 0, dropped = 0;
        if (set.Bag == "empty") ClearGrids(botItems, equipmentId, "Backpack", grid);
        foreach (var (slotKey, slot) in set.Slots)
        {
            if (slot.Root is not { } root || slotKey == "Backpack" && set.Bag != "set") continue;
            var inGrid = slot.Items.Where(i => i.ParentId == root.Id && i.Loc != null).ToList();
            if (inGrid.Count == 0) continue;
            var worn = botItems.FirstOrDefault(i => i.ParentId == equipmentId && i.SlotId == slotKey);
            if (worn == null || !string.Equals(worn.Template.ToString(), root.Tpl, StringComparison.OrdinalIgnoreCase)) continue;
            var wornId = worn.Id.ToString();
            var wornTpl = worn.Template.ToString();

            var gone = InGrids(botItems, wornId, wornTpl, grid);
            // 2.0.4 #289: 세트가 이 그릇에 탄창을 담지 않았으면 봇의 예비 탄창(탄째)은 남는 자리에 다시 넣는다 — 탄 한 묶음만 담아도 예비 탄창 0이 되던 것
            // 2.0.6: 예비 낱탄도 같다(탄창이 안 들어가는 총은 낱탄이 예비 전부). 세트가 탄을 담았으면 세트 것만.
            bool ownAmmo = isAmmo == null || inGrid.Any(i => isAmmo(i.Tpl));
            var spare = isMag == null || inGrid.Any(i => isMag(i.Tpl)) ? []
                : botItems.Where(i => i.ParentId == wornId && gone.Contains(i.Id.ToString()) && (isMag(i.Template.ToString()) || !ownAmmo && isAmmo!(i.Template.ToString())))
                    .Select(m => (Mag: m, Inside: botItems.Where(i => i.ParentId == m.Id.ToString()).ToList())).ToList();
            botItems.RemoveAll(i => gone.Contains(i.Id.ToString()));

            var used = new Dictionary<string, bool[,]>(StringComparer.Ordinal);
            foreach (var it in inGrid)
            {
                var loc = it.Loc!;
                if (it.SlotId is not { } gname || grid(wornTpl, gname) is not { } g || g.H <= 0 || g.V <= 0
                    || accepts?.Invoke(wornTpl, gname, it.Tpl) == false) { dropped++; continue; }
                var (w, h) = size(it.Tpl) ?? (1, 1);
                if (loc.R) (w, h) = (h, w);
                if (loc.X < 0 || loc.Y < 0 || loc.X + w > g.H || loc.Y + h > g.V) { dropped++; continue; }
                if (!used.TryGetValue(gname, out var cells)) used[gname] = cells = new bool[g.H, g.V];
                var clash = false;
                for (var x = loc.X; x < loc.X + w && !clash; x++)
                    for (var y = loc.Y; y < loc.Y + h; y++)
                        if (cells[x, y]) { clash = true; break; }
                if (clash) { dropped++; continue; }
                for (var x = loc.X; x < loc.X + w; x++)
                    for (var y = loc.Y; y < loc.Y + h; y++)
                        cells[x, y] = true;

                var ids = new Dictionary<string, string>(StringComparer.Ordinal) { [it.Id] = newId().ToString() };
                botItems.Add(Make(it, ids[it.Id], wornId, gname, new ItemLocation
                {
                    X = loc.X, Y = loc.Y, R = loc.R ? ItemRotation.Vertical : ItemRotation.Horizontal, IsSearched = true,
                }));
                // 그 아래 자식(탄창 안 탄, 총 부품 등)은 새 id로 이어 붙인다
                var front = new List<string> { it.Id };
                for (var d = 0; d < MaxDepth && front.Count > 0; d++)
                {
                    var next = new List<string>();
                    foreach (var c in slot.Items.Where(c => c.ParentId != null && front.Contains(c.ParentId) && !ids.ContainsKey(c.Id)))
                    {
                        ids[c.Id] = newId().ToString();
                        botItems.Add(Make(c, ids[c.Id], ids[c.ParentId!], c.SlotId, null));
                        next.Add(c.Id);
                    }
                    front = next;
                }
                placed++;
            }
            foreach (var (mag, inside) in spare)
                if (FreeSpot(size(mag.Template.ToString()) ?? (1, 1),
                    (grids?.Invoke(wornTpl) ?? []).Where(g => accepts?.Invoke(wornTpl, g.Name, mag.Template.ToString()) != false).ToList(), used) is { } spot)
                {
                    mag.SlotId = spot.Grid;
                    mag.Location = new ItemLocation { X = spot.X, Y = spot.Y, R = spot.R ? ItemRotation.Vertical : ItemRotation.Horizontal, IsSearched = true };
                    botItems.Add(mag);
                    botItems.AddRange(inside);
                }
        }
        return (placed, dropped);
    }

    /// <summary>봇이 그 그릇 격자에 넣은 것(자식까지) — 부착 자리(방탄판 등)는 격자 이름이 아니라 들지 않는다.</summary>
    private static HashSet<string> InGrids(List<Item> items, string boxId, string boxTpl, Func<string, string, (int H, int V)?> grid)
    {
        var ids = new HashSet<string>(items.Where(i => i.ParentId == boxId && i.SlotId is { } s && grid(boxTpl, s) != null).Select(i => i.Id.ToString()));
        for (var d = 0; d < MaxDepth; d++)
        {
            var more = items.Where(i => i.ParentId is { } p && ids.Contains(p) && !ids.Contains(i.Id.ToString())).Select(i => i.Id.ToString()).ToList();
            if (more.Count == 0) break;
            ids.UnionWith(more);
        }
        return ids;
    }

    /// <summary>입은 그릇(가방 등)의 격자를 비운다.</summary>
    private static void ClearGrids(List<Item> items, string equipmentId, string slot, Func<string, string, (int H, int V)?> grid)
    {
        if (items.FirstOrDefault(i => i.ParentId == equipmentId && i.SlotId == slot) is not { } worn) return;
        var gone = InGrids(items, worn.Id.ToString(), worn.Template.ToString(), grid);
        items.RemoveAll(i => gone.Contains(i.Id.ToString()));
    }

    /// <summary>격자들에서 이 크기가 들어갈 첫 빈자리(안 되면 돌려서). 찾으면 그 칸을 찬 것으로 표시한다.</summary>
    private static (string Grid, int X, int Y, bool R)? FreeSpot((int W, int H) s, IReadOnlyList<(string Name, int H, int V)> grids, Dictionary<string, bool[,]> used)
    {
        foreach (var (name, gh, gv) in grids)
        {
            if (gh <= 0 || gv <= 0) continue;
            if (!used.TryGetValue(name, out var cells)) used[name] = cells = new bool[gh, gv];
            foreach (var r in s.W == s.H ? new[] { false } : [false, true])
            {
                var (w, h) = r ? (s.H, s.W) : s;
                for (var y = 0; y + h <= gv; y++)
                    for (var x = 0; x + w <= gh; x++)
                    {
                        var free = true;
                        for (var i = x; i < x + w && free; i++)
                            for (var j = y; j < y + h; j++)
                                if (cells[i, j]) { free = false; break; }
                        if (!free) continue;
                        for (var i = x; i < x + w; i++)
                            for (var j = y; j < y + h; j++) cells[i, j] = true;
                        return (name, x, y, r);
                    }
            }
        }
        return null;
    }

    private static Item Make(LoadoutItem src, string id, string parentId, string? slotId, ItemLocation? loc)
    {
        var item = new Item { Id = new MongoId(id), Template = new MongoId(src.Tpl), ParentId = parentId, SlotId = slotId };
        if (loc != null) item.Location = loc;
        if (src.Count is { } n) item.Upd = new Upd { StackObjectsCount = n };
        return item;
    }
}
