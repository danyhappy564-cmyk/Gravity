using System;
using System.Collections.Generic;

namespace Gravity.Shared
{
    /// <summary>
    /// 2.0.0 좀비판(스폰은 게임, 맵 동시 상한만 Gravity)의 자리 예약. 방금 통과했지만 게임이 아직 다 세지 못한 무리의 인원을 잠깐 더한다.
    /// - 로딩 중: 나오는 봇은 모두 여기 적힌 무리에서 오므로 게임 집계와 예약 중 큰 쪽이 점유다(두 번 세지 않음).
    /// - 판 시작 뒤: 게임 집계 + 최근 HoldSec초 안에 통과한 무리. 잠깐 두 번 셀 수 있지만 상한을 넘기는 쪽이 아니라 늦게 채우는 쪽이다.
    /// 게임 스레드에서만 쓴다.
    /// </summary>
    public sealed class CapOnlyHold
    {
        public const float HoldSec = 20f;

        private readonly Func<object, object, bool> _same;
        private readonly List<(object Key, int Size, float Until)> _held = new List<(object, int, float)>();
        private bool _started;

        public CapOnlyHold(Func<object, object, bool> same) { _same = same; }

        public void Reset() { _held.Clear(); _started = false; }

        /// <summary>판 시작: 로딩 중 통과한 무리는 지금부터 HoldSec초 뒤에 예약을 푼다(그때는 게임이 모두 센다).</summary>
        public void Started(float now)
        {
            _started = true;
            for (int i = 0; i < _held.Count; i++) _held[i] = (_held[i].Key, _held[i].Size, now + HoldSec);
        }

        /// <summary>상한을 보지 않고 나오는 무리의 인원을 적어 둔다. 같은 무리를 다시 부르면 고쳐 적는다.</summary>
        public void Pass(object key, int size, float now)
        {
            _held.RemoveAll(h => _same(h.Key, key));
            if (size > 0) _held.Add((key, size, _started ? now + HoldSec : float.PositiveInfinity));
        }

        /// <summary>무리 전체 자리가 있으면 적어 두고 true. 없으면 false(게임 대기열이 나중에 다시 부른다).</summary>
        public bool TryPass(object key, int size, int cap, int alive, float now)
        {
            _held.RemoveAll(h => h.Until <= now);
            int others = 0;
            foreach (var h in _held) if (!_same(h.Key, key)) others += h.Size;
            int occupied = _started ? alive + others : Math.Max(alive, others);
            if (cap > 0 && occupied + size > cap) return false;
            Pass(key, size, now);
            return true;
        }
    }
}
