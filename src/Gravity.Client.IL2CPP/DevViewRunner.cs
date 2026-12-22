using System;
using UnityEngine;

namespace Gravity.Client
{
    /// <summary>SPT 5.0 (IL2CPP): injected MonoBehaviour that forwards Update/OnGUI to DevView (4.1 did this on the plugin itself).</summary>
    public sealed class DevViewRunner : MonoBehaviour
    {
        public DevViewRunner(IntPtr pointer) : base(pointer) { }

        private void Update() => Directors.DevView.Update();

        private void OnGUI() => Directors.DevView.OnGUI();
    }
}
