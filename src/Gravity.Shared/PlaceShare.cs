using System;
using System.Collections.Generic;

namespace Gravity.Shared
{
    /// <summary>배치 한 칸(봇×티어)에 든 세트 하나와 그 세트를 입을 비율(%). 나머지는 Gravity 장비.</summary>
    public sealed class PlacePart
    {
        public string Id { get; set; } = "";
        public double P { get; set; }
        public PlacePart() { }
        public PlacePart(string id, double p) { Id = id; P = p; }
    }

    /// <summary>
    /// AppleTree 배치 비율 셈(게임 안 창과 서버가 같은 규칙을 쓴다). 저장 형식은 "세트를 입을 비율 share + 세트마다 값 w"이고
    /// 화면은 세트마다 몇 %인지로 보인다: 비율 = share × w ÷ (w 합). 되돌릴 때 share = 비율 합, w = 비율.
    /// </summary>
    public static class PlaceShare
    {
        /// <summary>빈 칸에 처음 넣는 세트의 비율.</summary>
        public const double First = 50;

        private static double R(double v) => Math.Round(Math.Max(0, Math.Min(100, v)), 1);

        /// <summary>저장 형식 → 세트마다 %.</summary>
        public static List<PlacePart> Read(double share, IEnumerable<(string Id, double W)> sets)
        {
            var l = new List<(string Id, double W)>(sets);
            double sum = 0;
            foreach (var s in l) sum += Math.Max(0, s.W);
            var res = new List<PlacePart>();
            foreach (var s in l) res.Add(new PlacePart(s.Id, sum > 0 ? R(Math.Max(0, Math.Min(100, share)) * Math.Max(0, s.W) / sum) : 0));
            return res;
        }

        public static double Total(IEnumerable<PlacePart> cell)
        {
            double t = 0;
            foreach (var x in cell) t += x.P;
            return R(t);
        }

        public static double Of(IEnumerable<PlacePart> cell, string id)
        {
            foreach (var x in cell) if (x.Id == id) return x.P;
            return -1;
        }

        /// <summary>세트를 칸에 더한다. 빈 칸이면 50%, 이미 다른 세트가 있으면 그 칸의 세트 비율 합은 그대로 두고 똑같이 한몫을 나눠 받는다.</summary>
        public static List<PlacePart> Add(IReadOnlyList<PlacePart> cell, string id)
        {
            var res = new List<PlacePart>();
            foreach (var x in cell) if (x.Id != id) res.Add(new PlacePart(x.Id, x.P)); else return Copy(cell);
            var total = Total(res);
            if (res.Count == 0 || total <= 0) { res.Add(new PlacePart(id, First)); return res; }
            double keep = (double)res.Count / (res.Count + 1);
            foreach (var x in res) x.P = R(x.P * keep);
            res.Add(new PlacePart(id, R(total - Total(res))));
            return res;
        }

        /// <summary>세트를 뺀다. 남은 세트의 비율은 그대로, 빠진 몫은 Gravity 장비가 된다.</summary>
        public static List<PlacePart> Remove(IReadOnlyList<PlacePart> cell, string id)
        {
            var res = new List<PlacePart>();
            foreach (var x in cell) if (x.Id != id) res.Add(new PlacePart(x.Id, x.P));
            return res;
        }

        /// <summary>이 세트의 비율을 정한다. 다른 세트는 그대로 두고 Gravity 몫에서 가져오며, 모자랄 때만 다른 세트를 고르게 줄인다.</summary>
        public static List<PlacePart> Set(IReadOnlyList<PlacePart> cell, string id, double p)
        {
            var res = Copy(cell);
            p = R(p);
            double others = 0;
            foreach (var x in res) if (x.Id != id) others += x.P;
            foreach (var x in res)
                if (x.Id == id) x.P = p;
                else if (others + p > 100) x.P = R(x.P * (100 - p) / others);
            return res;
        }

        private static List<PlacePart> Copy(IReadOnlyList<PlacePart> cell)
        {
            var res = new List<PlacePart>();
            foreach (var x in cell) res.Add(new PlacePart(x.Id, x.P));
            return res;
        }
    }
}
