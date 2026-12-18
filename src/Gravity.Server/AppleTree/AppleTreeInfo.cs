namespace Gravity.AppleTree;

/// <summary>AppleTree: 사람이 맞춘 장비 세트를 만들고 봇에 입히는 화면. Gravity에 들어 있고 기본은 꺼짐.</summary>
public static class AppleTreeInfo
{
    public const string Version = GravityInfo.Version;
    public const string Id = "appletree";
    public const string Tag = "[Gravity AppleTree]";

    /// <summary>시험에서 켬 상태를 바꿀 때만 쓴다(없으면 저장된 Gravity 설정).</summary>
    internal static Func<bool>? OnSource { get; set; }

    /// <summary>켜져 있는지(설정 addons.appletree). 꺼져 있으면 세트 입히기·사진 그리기·이름표 가져오기가 모두 쉰다.</summary>
    public static bool On => OnSource?.Invoke() ?? Gravity.Core.GravityRuntime.Instance?.Store.Current.Gear?.AppleTreeOn ?? false;
}
