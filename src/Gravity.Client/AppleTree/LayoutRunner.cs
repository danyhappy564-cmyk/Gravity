using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using EFT.Utilities;
using UnityEngine;
using UnityEngine.UI;
#if SPT5
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif

namespace Gravity.Client.AppleTree
{
    /// <summary>
    /// 조끼 격자 화면 배치 재기: 서버가 준 배치 이름(템플릿 GridLayoutName)마다 게임과 같은 프리팹("UI/Rig Layouts/" + 이름)을
    /// 보이지 않는 캔버스에 펴고, 게임이 격자를 보여 줄 때처럼 격자 크기를 넣은 뒤(GridView.OnGridResized와 같은 값)
    /// 각 격자의 왼쪽 위 위치를 칸 단위(63px)로 서버에 보낸다. 메인 메뉴에서만, 한 프레임에 하나. 레이드에서는 묻지 않는다.
    /// </summary>
    public sealed class LayoutRunner : MonoBehaviour
    {
#if SPT5
        public LayoutRunner(IntPtr pointer) : base(pointer) { }
#endif

        private const string JobsPath = "/health/appletree/layouts/jobs", PutPath = "/health/appletree/layouts/put", Prefix = "UI/Rig Layouts/";
        private const float AskEvery = 10f, AskWhenIdle = 120f, AskAfterError = 60f, Cell = 63f;

        private sealed class Job { public string Name = ""; public List<(int H, int V)> Sizes = new(); }

        private readonly Queue<Job> _jobs = new();
        private Task<string>? _ask, _put;
        private GameObject? _holder;
        private float _next = 20f; // 게임이 메인 메뉴를 다 띄운 뒤에
        private int _done, _failed;

        private static bool InRaid => Singleton<GameWorld>.Instantiated;
        private static bool GameReady => Singleton<ItemFactory>.Instantiated;

        private void Update()
        {
            try { Tick(); }
            catch (Exception ex)
            {
                Log.Warn($"[AppleTree] 조끼 배치 오류 / rig layout error: {ex.Message}");
                _jobs.Clear();
                _next = Time.realtimeSinceStartup + AskAfterError;
            }
        }

        private void Tick()
        {
            var now = Time.realtimeSinceStartup;
            if (_put != null) { if (!_put.IsCompleted) return; _put = null; }
            if (InRaid) { _jobs.Clear(); return; }

            if (_jobs.Count > 0 && GameReady) { Measure(_jobs.Dequeue()); return; }

            if (_ask != null)
            {
                if (!_ask.IsCompleted) return;
                var got = _ask.IsFaulted ? -1 : Parse(_ask.Result);
                _ask = null;
                _next = now + (got < 0 ? AskAfterError : got > 0 ? 0.5f : AskWhenIdle);
                return;
            }
            if (now >= _next && GameReady) { _ask = ClientLink.QuietPostAsync(JobsPath, "{}"); _next = now + AskEvery; }
        }

        private int Parse(string json)
        {
            var r = string.IsNullOrWhiteSpace(json) ? null : ClientLink.Deserialize<LayoutJobsDto>(json);
            if (r?.Jobs == null) return 0;
            foreach (var j in r.Jobs)
            {
                if (j == null || string.IsNullOrEmpty(j.Name) || j.Sizes == null) continue;
                var job = new Job { Name = j.Name! };
                foreach (var p in j.Sizes)
                    if (p != null && p.Count == 2) job.Sizes.Add((p[0], p[1]));
                _jobs.Enqueue(job);
            }
            return r.Jobs.Count;
        }

        private void Measure(Job job)
        {
            GameObject? copy = null;
            try
            {
                var prefab = ResourcesCache.Pop<ContainedGridsView>(Prefix + job.Name);
                if (prefab == null) { Send(job.Name, null, "noprefab"); return; }
                copy = UnityEngine.Object.Instantiate(prefab.gameObject, Holder().transform, false);
                var views = Views(copy);
                if (views.Count == 0) { Send(job.Name, null, "nogrids"); return; }
                if (views.Count != job.Sizes.Count) { Send(job.Name, null, $"count {views.Count}/{job.Sizes.Count}"); return; }

                // 게임이 격자를 보여 줄 때와 같은 크기(칸 × 63 + 1)를 넣고 배치를 다시 계산
                for (int i = 0; i < views.Count; i++)
                {
                    var px = new Vector2(job.Sizes[i].H * Cell + 1, job.Sizes[i].V * Cell + 1);
                    var le = views[i].GetComponent<LayoutElement>();
                    if (le != null) { le.minWidth = px.x; le.minHeight = px.y; }
                    views[i].sizeDelta = px;
                }
                var root = copy.GetComponent<RectTransform>();
                for (int k = 0; k < 2; k++) { Canvas.ForceUpdateCanvases(); if (root != null) LayoutRebuilder.ForceRebuildLayoutImmediate(root); }

                var space = copy.transform;
#if SPT5
                var corners = new Il2CppStructArray<Vector3>(4);
#else
                var corners = new Vector3[4];
#endif
                var tops = new Vector3[views.Count];
                float minX = float.MaxValue, maxY = float.MinValue;
                for (int i = 0; i < views.Count; i++)
                {
                    views[i].GetWorldCorners(corners);
                    tops[i] = space.InverseTransformPoint(corners[1]); // 왼쪽 위
                    minX = Math.Min(minX, tops[i].x); maxY = Math.Max(maxY, tops[i].y);
                }
                var grids = new List<GridDto>();
                foreach (var t in tops)
                    grids.Add(new GridDto { X = Math.Round((t.x - minX) / Cell, 2), Y = Math.Round((maxY - t.y) / Cell, 2) });
                Send(job.Name, grids, null);
            }
            finally
            {
                if (copy != null) UnityEngine.Object.Destroy(copy);
            }
        }

        /// <summary>격자 칸 보기들(템플릿 격자 순서): 게임이 쓰는 _presetGridViews, 없으면 자식 순서.</summary>
        private static List<RectTransform> Views(GameObject copy)
        {
            var list = new List<RectTransform>();
            var tv = copy.GetComponent<TemplatedGridsView>();
#if SPT5
            Il2CppArrayBase<GridView>? arr = tv != null ? tv._presetGridViews : null;
#else
            GridView[]? arr = tv != null ? tv._presetGridViews : null;
#endif
            if (arr == null || arr.Length == 0) arr = copy.GetComponentsInChildren<GridView>(true);
            if (arr == null) return list;
            foreach (var g in arr)
            {
                var rt = g != null ? g.GetComponent<RectTransform>() : null;
                if (rt == null) return new List<RectTransform>(); // 빠진 칸이 있으면 순서를 믿을 수 없음
                list.Add(rt);
            }
            return list;
        }

        /// <summary>보이지 않는 캔버스(투명, 클릭 안 받음). 한 번 만들고 계속 쓴다.</summary>
        private GameObject Holder()
        {
            if (_holder != null) return _holder;
            _holder = new GameObject("AppleTreeLayoutProbe");
            UnityEngine.Object.DontDestroyOnLoad(_holder);
            var canvas = _holder.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -32000;
            var group = _holder.AddComponent<CanvasGroup>();
            group.alpha = 0f; group.interactable = false; group.blocksRaycasts = false;
            return _holder;
        }

        private void Send(string name, List<GridDto>? grids, string? error)
        {
            if (grids != null) _done++; else _failed++;
            _put = ClientLink.QuietPostAsync(PutPath, ClientLink.Serialize(new { name, grids, error }));
            if (grids == null || _done % 25 == 1)
                Log.Info($"[AppleTree] 조끼 배치 {(grids != null ? "잼" : "실패 " + error)} {name} (누적 {_done}·실패 {_failed})");
        }
    }

    /// <summary>서버 LayoutRoutes 응답(ClientLink 선 규칙: camelCase).</summary>
    internal sealed class LayoutJobsDto { public List<LayoutJobDto?>? Jobs { get; set; } }

    internal sealed class LayoutJobDto
    {
        public string? Name { get; set; }
        public List<List<int>?>? Sizes { get; set; }
    }

    internal sealed class GridDto
    {
        public double X { get; set; }
        public double Y { get; set; }
    }
}
