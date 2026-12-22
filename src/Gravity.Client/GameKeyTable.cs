using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Gravity.Client
{
    /// <summary>
    /// 게임 객체를 열쇠로 쓰는 표(RaidContext처럼 레이드마다 새로 만드는 곳에 둔다).
    /// 4.1(Mono): ConditionalWeakTable 그대로 — 게임 객체가 사라지면 항목도 사라진다.
    /// 5.0(IL2CPP): 열쇠가 interop 래퍼인데 interop 캐시는 래퍼를 약한 참조로만 쥔다. 래퍼가 GC되면 같은 게임 객체를 다시 받아도
    /// 새 래퍼라 ConditionalWeakTable에서 못 찾는다(분대 추적이 조용히 끊김, 2026-12-08 발견).
    /// → 네이티브 포인터를 열쇠로, 래퍼를 강하게 붙잡는다(래퍼의 강한 GC 핸들이 네이티브 객체를 살려 두어 포인터가 재사용되지 않음).
    /// 레이드가 끝나 표를 가진 RaidContext가 버려지면 함께 풀린다.
    /// </summary>
    internal sealed class GameKeyTable<TKey, TValue> where TKey : class where TValue : class
    {
#if SPT5
        private readonly Dictionary<IntPtr, (TKey Key, TValue Value)> _map = new Dictionary<IntPtr, (TKey, TValue)>();
        private readonly object _gate = new object();

        private static IntPtr Ptr(TKey key) =>
            key is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o ? o.Pointer
                : throw new ArgumentException("게임 객체가 아닌 열쇠: " + key.GetType().Name);

        public bool TryGetValue(TKey key, out TValue value)
        {
            lock (_gate)
            {
                if (key != null && _map.TryGetValue(Ptr(key), out var e)) { value = e.Value; return true; }
            }
            value = null!;
            return false;
        }

        /// <summary>ConditionalWeakTable.Add처럼 이미 있으면 예외.</summary>
        public void Add(TKey key, TValue value)
        {
            lock (_gate) _map.Add(Ptr(key), (key, value));
        }

        public void AddOrUpdate(TKey key, TValue value)
        {
            lock (_gate) _map[Ptr(key)] = (key, value);
        }

        public bool Remove(TKey key)
        {
            lock (_gate) return key != null && _map.Remove(Ptr(key));
        }

        public TValue GetValue(TKey key, Func<TKey, TValue> create)
        {
            lock (_gate)
            {
                var p = Ptr(key);
                if (_map.TryGetValue(p, out var e)) return e.Value;
                var v = create(key);
                _map[p] = (key, v);
                return v;
            }
        }
#else
        private readonly ConditionalWeakTable<TKey, TValue> _table = new ConditionalWeakTable<TKey, TValue>();

        public bool TryGetValue(TKey key, out TValue value) => _table.TryGetValue(key, out value!);
        public void Add(TKey key, TValue value) => _table.Add(key, value);
        public void AddOrUpdate(TKey key, TValue value) { _table.Remove(key); _table.Add(key, value); }
        public bool Remove(TKey key) => _table.Remove(key);
        public TValue GetValue(TKey key, Func<TKey, TValue> create) => _table.GetValue(key, k => create(k));
#endif
    }
}
