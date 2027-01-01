namespace Gravity.Spawn;

/// <summary>
/// 블랙아웃 랩·좀비판을 정하는 주사위 눈을 그 맵의 레이드가 시작될 때까지 들고 있는다.
/// 맵 목록은 사람마다 따로 받는다. 목록을 줄 때마다 새로 굴리면 협동에서 한 사람은 블랙아웃 랩, 다른 사람은 평소 랩으로 갈라진다.
/// 눈만 들고 있고 판정은 목록을 줄 때 지금 확률로 하므로, 웹에서 확률을 바꾸면 바로 따른다.
/// 맵 자료는 협동에서도 판마다 한 번만 만들어진다(방장) → 그때 그 맵의 눈만 새로 굴린다. 먼저 끝나 목록을 다시 받는 사람도 모두 같은 눈을 본다.
/// </summary>
public sealed class MapRolls
{
    private readonly Random _rnd;
    private readonly object _lock = new();
    private double _dark, _labZombie, _factoryZombie;

    public MapRolls(Random rnd) { _rnd = rnd; DrawLab(); DrawFactory(); }

    public (double Dark, double LabZombie, double FactoryZombie) Now { get { lock (_lock) return (_dark, _labZombie, _factoryZombie); } }

    /// <summary>이 맵의 레이드가 시작됐다: 그 맵에 쓰인 눈만 새로 굴린다. 다른 맵이면 그대로.</summary>
    public void Played(string? mapId)
    {
        switch (mapId?.ToLowerInvariant())
        {
            case Gravity.Events.ZombieMapGate.Lab or DarkLabRaid.MapId or Gravity.Events.ZombieMapGate.LabEvent: lock (_lock) DrawLab(); break;
            case Gravity.Events.ZombieMapGate.Factory or Gravity.Events.ZombieMapGate.FactoryEvent: lock (_lock) DrawFactory(); break;
        }
    }

    private void DrawLab() { _dark = _rnd.NextDouble(); _labZombie = _rnd.NextDouble(); }
    private void DrawFactory() => _factoryZombie = _rnd.NextDouble();
}
