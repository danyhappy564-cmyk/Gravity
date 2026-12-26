using System;

namespace Gravity.Shared
{
    /// <summary>
    /// 2.0.5 레이드 동안만 올려 두는 숫자 하나. Restore가 원래 값으로 되돌린다(한 번만, 그 사이 다른 모드가 바꿨으면 그대로 둔다).
    /// 원래 값이 더 크면 건드리지 않는다. 게임 스레드에서만 쓴다.
    /// </summary>
    public sealed class RaisedValue
    {
        private readonly Func<int> _get;
        private readonly Action<int> _set;
        private readonly int _to;
        private bool _raised;

        public int Original { get; }

        private RaisedValue(Func<int> get, Action<int> set, int to) { _get = get; _set = set; _to = to; Original = get(); }

        public static RaisedValue Raise(Func<int> get, Action<int> set, int to)
        {
            var r = new RaisedValue(get, set, to);
            if (r.Original < to) { set(to); r._raised = true; }
            return r;
        }

        public void Restore()
        {
            if (!_raised) return;
            _raised = false;
            if (_get() == _to) _set(Original);
        }
    }
}
