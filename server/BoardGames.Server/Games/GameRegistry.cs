namespace BoardGames.Server.Games;

/// <summary>サーバーで遊べるゲームの一覧。ゲームを AWS に移したら、ここに足す。</summary>
public sealed class GameRegistry
{
    // ID からゲームを引く表
    readonly Dictionary<string, IGameEngine> _engines;

    // ゲームの一覧から表を作る
    public GameRegistry(IEnumerable<IGameEngine> engines) => _engines = engines.ToDictionary(e => e.Id);

    // サーバーで遊べるすべてのゲーム
    public static GameRegistry Default() => new GameRegistry(new IGameEngine[]
    {
        new VanishEngine(),
        new GobbletEngine(),
        new QuartoEngine(),
        new GeisterEngine(),
        new BattleLineEngine(),
        new CenturyGhostEngine(),
        new GhostReversaEngine(),
        new GhostTrendEngine(),
        new GhostJewelEngine(),
        new GhostSecretEngine(),
        new GhostGoldEngine(),
        new GhostDerbyEngine(),
        new GhostPushEngine(),
        new GhostLanternEngine(),
    });

    // ID からゲームを探す（なければ null）
    public IGameEngine? Find(string id) => _engines.GetValueOrDefault(id);

    /// <summary>ゲームの ID の一覧（ランキングなどの API で、知らないゲームをはねるため）。</summary>
    public IReadOnlyCollection<string> Ids => _engines.Keys;
}
