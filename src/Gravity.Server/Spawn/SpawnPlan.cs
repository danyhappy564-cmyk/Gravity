namespace Gravity.Spawn;

/// <summary>맵 기본 정보(서버 로드 때 DB에서 모음). BasePmc·BaseScav는 바닐라 레이드 한 판 기준 인원.
/// ExtraZones = PMC·스캐브 목록 밖이지만 클라 스캐브 보충이 쓰는 구역, LairZones = 그중 보스 항목 구역(설정이 없으면 끔, 2.0.0).</summary>
public sealed record MapInfo(string Id, int BasePmc, int BaseScav, int DbRaidSec, string[] PmcZones, string[] ScavZones,
    string[]? ExtraZones = null, string[]? LairZones = null);

/// <summary>Difficulty = 분대장 난이도. Escorts = 대원(Size − 1명)마다 따로 뽑은 난이도(대원마다 난이도 켬), null = 분대 전체가 Difficulty 하나.</summary>
public sealed record PmcGroup(int TimeSec, bool Usec, int Size, string Difficulty, bool IsStart, string[]? Escorts = null)
{
    /// <summary>로그용 난이도 표기: 분대장 난이도, 대원 난이도가 따로 있으면 뒤에 (+대원들).</summary>
    public string DifficultyText() => Escorts is { Length: > 0 } e ? $"{Difficulty} (+{string.Join(",", e)})" : Difficulty;
}

/// <summary>IsStart: 설정한 시작 지연 시각에 함께 준비하는 시작 스캐브 묶음입니다.</summary>
public sealed record ScavWave(int TimeMinSec, int TimeMaxSec, int SlotsMin, int SlotsMax, bool IsStart = false);

public sealed record SpawnPlan(
    string MapId, int RaidSec, int SimStartSec, int Seed, string Style,
    List<PmcGroup> Groups, List<ScavWave> ScavWaves, int BotCap, int DroppedPmcs)
{
    /// <summary>이 판 PMC 난이도 비율(보충 분대도 같은 비율을 쓴다).</summary>
    public PmcDiffMix? DiffMix { get; init; }
    public int PmcTotal => Groups.Sum(g => g.Size);
    public int StartPmcs => Groups.Where(g => g.IsStart).Sum(g => g.Size);

    public string Summary =>
        L.English
            ? $"{MapId} raid {RaidSec / 60}min (start {SimStartSec}s) style {Style} PMC start {StartPmcs} ({Groups.Count(g => g.IsStart)} groups)"
              + $" + waves {Groups.Count(g => !g.IsStart)} groups ({PmcTotal - StartPmcs})"
              + (DroppedPmcs > 0 ? $" dropped by limits {DroppedPmcs}" : "")
              + (ScavWaves.Count > 0 ? $" scav waves {ScavWaves.Count} (up to {ScavWaves.Sum(w => w.SlotsMax)})" : " scavs vanilla")
              + $" seed {Seed}"
            : $"{MapId} 레이드 {RaidSec / 60}분(시작 {SimStartSec}초) 방식 {Style} PMC 시작 {StartPmcs}({Groups.Count(g => g.IsStart)}그룹)"
              + $"+웨이브 {Groups.Count(g => !g.IsStart)}그룹({PmcTotal - StartPmcs}명)"
              + (DroppedPmcs > 0 ? $" 제한으로 뺀 {DroppedPmcs}명" : "")
              + (ScavWaves.Count > 0 ? $" 스캐브 웨이브 {ScavWaves.Count}개({ScavWaves.Sum(w => w.SlotsMax)}명 이하)" : " 스캐브 바닐라 유지")
              + $" 시드 {Seed}";
}
