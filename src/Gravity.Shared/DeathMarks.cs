using System.Collections.Generic;

namespace Gravity.Shared
{
    /// <summary>
    /// 최근 사망 기록(12-19 사용자: "PMC를 잡으면 PMC들이 뿅하고 나온다"). 상한이 찼거나 PMC 사이 거리(80m)에 막혀 줄 서 있던 분대는
    /// 게임이 3초마다 다시 시도하므로, 한 명이 죽는 순간 자리와 거리 규칙이 함께 풀려 바로(때로는 죽은 그 자리 근처에) 나왔다.
    /// 죽은 봇의 상한 자리(Seats)와 PMC가 죽은 지점(PmcSpots)을 정한 시간 동안 그대로 차 있는 것으로 본다. 시간 0 = 끔.
    /// </summary>
    public sealed class DeathMarks
    {
        private const float KeepSec = 300f;
        private readonly List<(Vec3 Pos, float At, bool Pmc, bool Seat)> _list = new List<(Vec3, float, bool, bool)>();

        public void Add(Vec3 pos, float now, bool pmc, bool seat)
        {
            _list.RemoveAll(d => now - d.At > KeepSec);
            _list.Add((pos, now, pmc, seat));
        }

        /// <summary>아직 비워 두는 상한 자리 수(상한에 세는 봇만).</summary>
        public int Seats(float now, double holdSec)
        {
            int n = 0;
            for (int i = 0; i < _list.Count; i++) if (_list[i].Seat && now - _list[i].At < holdSec) n++;
            return n;
        }

        /// <summary>PMC가 죽은 지 얼마 안 된 지점을 into에 더하고 더한 수를 돌려준다.</summary>
        public int PmcSpots(float now, double holdSec, List<Vec3> into)
        {
            int n = 0;
            for (int i = 0; i < _list.Count; i++)
                if (_list[i].Pmc && now - _list[i].At < holdSec) { into.Add(_list[i].Pos); n++; }
            return n;
        }
    }
}
