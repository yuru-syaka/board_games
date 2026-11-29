// ゴースト・マルバツ以外の 6 本。どれも「初期局面を作る ＋ ルールで判定 ＋ NetProtocol で文字列にする」だけで、
// ルールそのものは shared/ の Logic（Unity と同じコード）を呼ぶ。
// 初期局面の乱数は種（seed）から作るので、同じ種なら必ず同じ局面になる（サーバーは毎回並べ直すため）。

using Gobblet = BoardGames.Gobblet;
using Quarto = BoardGames.Quarto;
using Geister = BoardGames.Geister;
using BattleLine = BoardGames.BattleLine;
using Century = BoardGames.CenturyGhost;
using Reversa = BoardGames.GhostReversa;
using Push = BoardGames.GhostPush;

namespace BoardGames.Server.Games;

/// <summary>ゴースト・ゴブル。完全情報なので、両方の席に同じ局面を送る。</summary>
public sealed class GobbletEngine : IGameEngine
{
    // ルール（どの対局でも同じものを使う）
    static readonly Gobblet.GobbletRules Rules = new();

    // ゲームの ID
    public string Id => "gobblet";

    // 種から初期局面を作り、共通の RuleSession に渡す
    public IGameSession Start(int seed) => new RuleSession<Gobblet.GobbletState, Gobblet.GobbletMove>(
        Gobblet.GobbletState.Initial(new Random(seed).Next(2)),
        Rules, Rules.IsLegal, s => s.CurrentPlayer,
        Gobblet.Online.GobbletNetProtocol.TryDecodeMove, Gobblet.Online.GobbletNetProtocol.EncodeMove,
        (s, seat) => Gobblet.Online.GobbletNetProtocol.EncodeSnapshot(s));
}

/// <summary>ゴースト・クアルト。完全情報だが、局面は席ごとの視点で送る（形式がそうなっているため）。</summary>
public sealed class QuartoEngine : IGameEngine
{
    // ルール（どの対局でも同じものを使う）
    static readonly Quarto.QuartoRules Rules = new();

    // ゲームの ID
    public string Id => "quarto";

    // 種から初期局面を作り、共通の RuleSession に渡す
    public IGameSession Start(int seed) => new RuleSession<Quarto.QuartoState, Quarto.QuartoMove>(
        Quarto.QuartoSetup.CreateRandom(new Random(seed)),
        Rules, Rules.IsLegal, s => s.CurrentPlayer,
        Quarto.Online.QuartoNetProtocol.TryDecodeMove, Quarto.Online.QuartoNetProtocol.EncodeMove,
        (s, seat) => Quarto.Online.QuartoNetProtocol.EncodeSnapshot(Quarto.MatchSnapshot.For(s, seat)));
}

/// <summary>ゴースト・ブラフ。相手の駒の種類は、席ごとに伏せて送る。</summary>
public sealed class GeisterEngine : IGameEngine
{
    // ルール（どの対局でも同じものを使う）
    static readonly Geister.GeisterRules Rules = new();

    // ゲームの ID
    public string Id => "geister";

    // 種から初期局面を作り、共通の RuleSession に渡す
    public IGameSession Start(int seed) => new RuleSession<Geister.GeisterState, Geister.GeisterMove>(
        Geister.GeisterSetup.CreateRandom(new Random(seed)),
        Rules, Rules.IsLegal, s => s.CurrentPlayer,
        Geister.Online.GeisterNetProtocol.TryDecodeMove, Geister.Online.GeisterNetProtocol.EncodeMove,
        (s, seat) => Geister.Online.GeisterNetProtocol.EncodeSnapshot(Geister.MatchSnapshot.For(s, seat)));
}

/// <summary>ゴースト・ライン。相手の手札は枚数だけ、山札は残りの枚数だけを送る。</summary>
public sealed class BattleLineEngine : IGameEngine
{
    // ルール（どの対局でも同じものを使う）
    static readonly BattleLine.BattleLineRules Rules = new();

    // ゲームの ID
    public string Id => "battleline";

    // 種から初期局面を作り、共通の RuleSession に渡す
    public IGameSession Start(int seed) => new RuleSession<BattleLine.BattleLineState, BattleLine.BattleLineMove>(
        BattleLine.BattleLineSetup.CreateRandom(new Random(seed)),
        Rules, Rules.IsLegal, s => s.CurrentPlayer,
        BattleLine.Online.BattleLineNetProtocol.TryDecodeMove, BattleLine.Online.BattleLineNetProtocol.EncodeMove,
        (s, seat) => BattleLine.Online.BattleLineNetProtocol.EncodeSnapshot(BattleLine.MatchSnapshot.For(s, seat)));
}

/// <summary>センチュリー・ゴースト。山札 2 つの並びは送らない（枚数だけ）。</summary>
public sealed class CenturyGhostEngine : IGameEngine
{
    // ルール（どの対局でも同じものを使う）
    static readonly Century.CenturyRules Rules = new();

    // ゲームの ID
    public string Id => "centuryghost";

    // 種から初期局面を作り、共通の RuleSession に渡す
    public IGameSession Start(int seed) => new RuleSession<Century.CenturyState, Century.CenturyMove>(
        Century.CenturySetup.CreateRandom(new Random(seed)),
        Rules, Rules.IsLegal, s => s.CurrentPlayer,
        Century.Online.CenturyNetProtocol.TryDecodeMove, Century.Online.CenturyNetProtocol.EncodeMove,
        (s, seat) => Century.Online.CenturyNetProtocol.EncodeSnapshot(Century.MatchSnapshot.For(s, seat)));
}

/// <summary>ゴースト・リバーサ。相手の裏向きの駒の色・手駒の内訳・捨てた色は、席ごとに伏せて送る。</summary>
public sealed class GhostReversaEngine : IGameEngine
{
    // ルール（どの対局でも同じものを使う）
    static readonly Reversa.ReversaRules Rules = new();

    // ゲームの ID
    public string Id => "ghostreversa";

    // 種から初期局面を作り、共通の RuleSession に渡す
    public IGameSession Start(int seed) => new RuleSession<Reversa.ReversaState, Reversa.ReversaMove>(
        Reversa.ReversaSetup.CreateRandom(new Random(seed)),
        Rules, Rules.IsLegal, s => s.CurrentPlayer,
        Reversa.Online.ReversaNetProtocol.TryDecodeMove, Reversa.Online.ReversaNetProtocol.EncodeMove,
        (s, seat) => Reversa.Online.ReversaNetProtocol.EncodeSnapshot(Reversa.MatchSnapshot.For(s, seat)));
}

/// <summary>ゴースト・プッシュ。完全情報なので、両方の席に同じ局面を送る（視点の番号だけ変える）。</summary>
public sealed class GhostPushEngine : IGameEngine
{
    // ルール（どの対局でも同じものを使う）
    static readonly Push.PushRules Rules = new();

    // ゲームの ID
    public string Id => "ghostpush";

    // 種から初期局面を作り、共通の RuleSession に渡す
    public IGameSession Start(int seed) => new RuleSession<Push.PushState, Push.PushMove>(
        Push.PushSetup.Create(new Random(seed).Next(2)),
        Rules, Rules.IsLegal, s => s.CurrentPlayer,
        Push.Online.PushNetProtocol.TryDecodeMove, Push.Online.PushNetProtocol.EncodeMove,
        (s, seat) => Push.Online.PushNetProtocol.EncodeSnapshot(Push.MatchSnapshot.For(s, seat)));
}
