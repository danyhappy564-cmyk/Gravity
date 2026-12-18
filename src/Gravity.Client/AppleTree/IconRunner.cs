using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using Diz.DependencyManager;
using Diz.Resources;
using EFT.Customization;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using JsonType;
using UnityEngine;
#if SPT5
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#else
using ResourceIcon = IResourceIcon; // 5.0에서 이름만 바뀐 같은 형식
#endif

namespace Gravity.Client.AppleTree
{
    /// <summary>
    /// 사진 할 일 처리(매 프레임 조금씩):
    /// 메인 메뉴에서 서버에 할 일을 묻고(롱폴링 — 일이 생기면 서버가 바로 답함) → 받은 겉모습 아이템으로 게임 아이템 트리를 만들어
    /// 게임 아이콘 렌더러로 최대 4장을 동시에 그리고 → Sprite가 생기면 PNG 또는 JPEG로 줄 세워 올린다(올리는 동안에도 그림).
    /// 옷은 번들을 붙잡아야 해서 한 번에 하나만(그동안 아이템은 시작하지 않음).
    /// 레이드에 들어가면 그리던 것은 실패 없이 버리고(서버가 20초 뒤 다시 줌), 10초마다 "레이드 중"만 알린다.
    /// 12-15 측정: 기본 사진 준비 중앙값 47ms·조립품 168ms·성공 최대 559ms, 4장 동시 = 1장씩보다 2~4배 빠름.
    /// </summary>
    public sealed class IconRunner : MonoBehaviour
    {
#if SPT5
        public IconRunner(IntPtr pointer) : base(pointer) { }
#endif

        private const string JobsPath = "/health/appletree/icons/jobs", PutPath = "/health/appletree/icons/put";
        private const float AskAfterError = 30f, AskWhenOff = 30f, RaidEvery = 10f, DrawTimeout = 4f, ClothTimeout = 15f;
        private const int MaxActive = 4;

        private sealed class Job { public string Hash = ""; public bool Force; public List<ItemDto> Items = new(); public string? Cloth; public int Tries; }
        private sealed class Active { public Job Job = null!; public ResourceIcon? Icon; public int Frames; public float Deadline; }

        private readonly Queue<Job> _jobs = new();
        private readonly List<Active> _active = new();
        private readonly Queue<string> _outbox = new();
        private Task<string>? _ask, _put;
        private string _fmt = "png";
        // 옷: 하나만. 번들을 붙잡은 토큰(다 올라오면 그림), 그릴 옷
        private Active? _cloth;
        private bool _clothBegun;
        private DependencyGraph<IEasyBundle>.Token? _bundle;
        private CustomizationClothing? _clothing;
        private float _next;
        private int _done, _failed;

        private static bool InRaid => Singleton<GameWorld>.Instantiated;
        private static bool GameReady => Singleton<ItemFactory>.Instantiated && Singleton<ItemIconCreator>.Instantiated;

        private void Update()
        {
            try { Tick(); }
            catch (Exception ex)
            {
                Log.Warn($"[AppleTree] 사진 처리 오류 / photo error: {ex.Message}");
                foreach (var a in _active) Send(a.Job.Hash, null, "exception");
                if (_cloth != null) Send(_cloth.Job.Hash, null, "exception");
                DropAll();
                _next = Time.realtimeSinceStartup + AskAfterError;
            }
        }

        private void Tick()
        {
            var now = Time.realtimeSinceStartup;
            PumpUploads();

            if (_ask != null && _ask.IsCompleted)
            {
                if (_ask.IsFaulted) _next = now + AskAfterError;
                else if (!InRaid) _next = now + (Parse(_ask.Result) ? 0f : AskWhenOff); // AppleTree가 꺼져 있으면 30초마다만 묻는다
                _ask = null;
            }

            if (InRaid)
            {
                // 레이드 중에는 그리지 않는다: 하던 것·받아 둔 것은 버림(서버가 나중에 다시 준다), 10초마다 알림만
                if (_active.Count > 0 || _cloth != null || _jobs.Count > 0) { DropAll(); _jobs.Clear(); }
                if (_ask == null && now >= _next) { _ask = ClientLink.QuietPostAsync(JobsPath, "{\"raid\":true}"); _next = now + RaidEvery; }
                return;
            }

            if (_cloth != null) DrawCloth(now);
            else
            {
                for (int i = _active.Count - 1; i >= 0; i--) Step(_active[i], now);
                while (_active.Count < MaxActive && _jobs.Count > 0 && GameReady)
                {
                    if (_jobs.Peek().Cloth != null)
                    {
                        if (_active.Count == 0) StartCloth(_jobs.Dequeue(), now);
                        break; // 옷은 아이템이 다 끝난 뒤 혼자
                    }
                    StartItem(_jobs.Dequeue(), now);
                }
            }

            // 게임 아이콘 메모리 캐시(ItemIconCreator.ClearMemoryCache)는 비우지 않는다: 12-15 게임 확인에서
            // 캐릭터 화면을 연 채 비우자 창고·장비칸 아이콘이 전부 빈칸이 됨(화면이 쓰는 그림까지 지움).
            // 메모리는 사진 2,000장쯤에 +0.4GB — 설정의 '자동으로 그리기' 안내 글이 이것을 알린다.

            // 롱폴링: 손에 든 일이 적을 때만 묻는다(서버는 일이 생기면 바로, 없으면 10초 뒤 빈 답)
            if (_ask == null && now >= _next && GameReady && _jobs.Count < MaxActive) _ask = ClientLink.QuietPostAsync(JobsPath, "{}");
        }

        /// <summary>할 일을 줄에 넣는다. AppleTree가 서버에서 꺼져 있으면 false.</summary>
        private bool Parse(string json)
        {
            var r = string.IsNullOrWhiteSpace(json) ? null : ClientLink.Deserialize<JobsDto>(json);
            if (r == null) return true;
            if (r.Off) { _jobs.Clear(); return false; }
            if (r.Fmt == "jpg" || r.Fmt == "png") _fmt = r.Fmt;
            foreach (var j in r.Jobs ?? new List<JobDto?>())
            {
                if (j == null || string.IsNullOrEmpty(j.Hash) || Holding(j.Hash!)) continue;
                var cloth = j.Cloth is { Length: 24 } ? j.Cloth : null;
                if (cloth == null && j.Items == null) continue;
                _jobs.Enqueue(new Job { Hash = j.Hash!, Force = j.Force, Cloth = cloth, Items = j.Items ?? new List<ItemDto>() });
            }
            return true;
        }

        /// <summary>이미 손에 든 일(서버가 20초 뒤 다시 준 것)은 겹쳐 받지 않는다.</summary>
        private bool Holding(string hash)
        {
            foreach (var a in _active) if (a.Job.Hash == hash) return true;
            if (_cloth != null && _cloth.Job.Hash == hash) return true;
            foreach (var j in _jobs) if (j.Hash == hash) return true;
            return false;
        }

        /// <summary>그리던 것을 모두 놓는다. 옷 렌더러를 열어 두었으면 닫는다(미리보기 물체 정리).</summary>
        private void DropAll()
        {
            _active.Clear();
            _cloth = null; _clothing = null;
            if (_clothBegun)
            {
                _clothBegun = false;
                try { Singleton<ClothingIconCreator>.Instance.End(); } catch { /* 이미 없어짐 */ }
            }
            if (_bundle != null)
            {
                try { _bundle.Release(); } catch { /* 이미 놓음 */ }
                _bundle = null;
            }
        }

        private void StartItem(Job job, float now)
        {
            var root = BuildTree(job.Items, out var why);
            if (root == null) { Send(job.Hash, null, why ?? "tree"); return; }
            var icon = ItemViewFactory.LoadItemIcon(root, 1, job.Force);
            if (icon == null) { Send(job.Hash, null, "noicon"); return; }
            _active.Add(new Active { Job = job, Icon = icon, Deadline = now + DrawTimeout });
        }

        private void Step(Active a, float now)
        {
            var sprite = a.Icon?.Sprite;
            if (sprite == null)
            {
                if (now <= a.Deadline) return;
                _active.Remove(a);
                // 한 번은 뒤로 미뤄 다시(번들을 처음 읽는 중일 수 있음), 두 번째도 안 되면 실패
                if (++a.Job.Tries < 2) _jobs.Enqueue(a.Job);
                else Send(a.Job.Hash, null, "timeout");
                return;
            }
            // 받침 그림(아이템에 모델이 없을 때 게임이 쓰는 '?' 그림)은 실패로
            if ((sprite.name ?? "").IndexOf("What", StringComparison.OrdinalIgnoreCase) >= 0) { _active.Remove(a); Send(a.Job.Hash, null, "noprefab"); return; }
            if (++a.Frames < 2) return; // 텍스처가 다 채워지도록 한 프레임 더
            _active.Remove(a);
            var (data, error) = IconCapture.Encode(sprite, _fmt);
            Send(a.Job.Hash, data, error);
        }

        /// <summary>
        /// 옷: 게임 옷 상점 화면과 같은 길 — 옷 번들을 먼저 붙잡고(IEasyAssets.Retain), 다 올라오면
        /// 옷 아이콘 렌더러로 그린다. Begin()이 만든 미리보기 물체와 번들은 DropAll()에서 놓는다.
        /// </summary>
        private void StartCloth(Job job, float now)
        {
            if (!Singleton<CustomizationSolver>.Instantiated || !Singleton<ClothingIconCreator>.Instantiated || !Singleton<IEasyAssets>.Instantiated) { Send(job.Hash, null, "clothnotready"); return; }
            var clothing = Singleton<CustomizationSolver>.Instance.GetItem(new MongoID(job.Cloth!));
            var path = clothing?.Prefab?.path;
            if (clothing == null || string.IsNullOrEmpty(path)) { Send(job.Hash, null, "nocloth"); return; }
#if SPT5
            var keys = new Il2CppSystem.Collections.Generic.List<string>();
            keys.Add(path);
            _bundle = Singleton<IEasyAssets>.Instance.Retain(keys.Cast<Il2CppSystem.Collections.Generic.IEnumerable<string>>());
#else
            _bundle = Singleton<IEasyAssets>.Instance.Retain(new[] { path! });
#endif
            _cloth = new Active { Job = job, Deadline = now + ClothTimeout };
            _clothing = clothing;
        }

        private void DrawCloth(float now)
        {
            var a = _cloth!;
            if (_clothing != null)
            {
                // 번들이 다 올라왔으면 그리기 시작(한 번)
                if (_bundle != null && !_bundle.Finished) { if (now > a.Deadline) { Send(a.Job.Hash, null, "bundletimeout"); DropAll(); } return; }
                var creator = Singleton<ClothingIconCreator>.Instance;
                creator.Begin();
                _clothBegun = true;
                a.Icon = creator.GetIcon(_clothing, new IntVec2(256, 256));
                _clothing = null;
            }
            if (a.Icon == null) { Send(a.Job.Hash, null, "noicon"); DropAll(); return; }
            var sprite = a.Icon.Sprite;
            if (sprite == null) { if (now > a.Deadline) { Send(a.Job.Hash, null, "timeout"); DropAll(); } return; }
            if (++a.Frames < 2) return;
            var (data, error) = IconCapture.Encode(sprite, _fmt);
            Send(a.Job.Hash, data, error);
            DropAll();
        }

        private static Item? BuildTree(List<ItemDto> items, out string? why)
        {
            why = null;
#if SPT5
            var arr = new Il2CppReferenceArray<FlatItem>(items.Count);
#else
            var arr = new FlatItem[items.Count];
#endif
            string? rootId = null;
            for (int i = 0; i < items.Count; i++)
            {
                var o = items[i];
                if (o == null || string.IsNullOrEmpty(o._id) || string.IsNullOrEmpty(o._tpl)) { why = "format"; return null; }
                var f = new FlatItem { _id = new MongoID(o._id), _tpl = new MongoID(o._tpl) };
                if (o.parentId != null)
                {
#if SPT5
                    f.parentId = new Il2CppSystem.Nullable<MongoID>(new MongoID(o.parentId));
#else
                    f.parentId = new MongoID(o.parentId);
#endif
                    f.slotId = o.slotId ?? "";
                }
                else rootId = o._id;
                arr[i] = f;
            }
            if (rootId == null) { why = "noroot"; return null; }
            var res = Singleton<ItemFactory>.Instance.FlatItemsToTree(arr, true, null);
            var dict = res.Items;
            if (dict == null || !dict.ContainsKey(rootId)) { why = "notree"; return null; }
            return dict[rootId];
        }

        /// <summary>올릴 것을 줄 세운다(한 번에 하나씩 보내되 그리기는 멈추지 않음).</summary>
        private void Send(string hash, byte[]? data, string? error)
        {
            if (data != null) _done++; else _failed++;
            // "png" 이름은 JPEG여도 그대로(서버가 머리 바이트로 가림)
            _outbox.Enqueue(ClientLink.Serialize(new { hash, png = data != null ? Convert.ToBase64String(data) : null, error }));
            if ((_done + _failed) % 20 == 1 || data == null)
                Log.Info($"[AppleTree] 사진 {(data != null ? "그림" : "실패 " + error)} {hash} (누적 {_done}·실패 {_failed})");
        }

        private void PumpUploads()
        {
            if (_put != null)
            {
                if (!_put.IsCompleted) return;
                if (_put.IsFaulted) Log.Warn($"[AppleTree] 사진 올리기 실패 / upload failed: {_put.Exception?.GetBaseException().Message}");
                _put = null;
            }
            if (_outbox.Count > 0) _put = ClientLink.QuietPostAsync(PutPath, _outbox.Dequeue());
        }
    }

    /// <summary>서버 IconRoutes 응답(ClientLink 선 규칙: camelCase).</summary>
    internal sealed class JobsDto
    {
        public bool Off { get; set; }
        public string? Fmt { get; set; }
        public List<JobDto?>? Jobs { get; set; }
    }

    internal sealed class JobDto
    {
        public string? Hash { get; set; }
        public bool Force { get; set; }
        public string? Cloth { get; set; }
        public List<ItemDto>? Items { get; set; }
    }

    /// <summary>게임 아이템 하나(프로필 저장 형식 이름 그대로).</summary>
    internal sealed class ItemDto
    {
        public string? _id { get; set; }
        public string? _tpl { get; set; }
        public string? parentId { get; set; }
        public string? slotId { get; set; }
    }
}
