using System.Diagnostics.CodeAnalysis;
using BoardGames.Core;
using BoardGames.Vanish;
using BoardGames.Vanish.Online;

namespace BoardGames.Server.Games;

/// <summary>ゴースト・マルバツゲーム。完全情報なので、両方の席に同じ局面を送る。</summary>
public sealed class VanishEngine : IGameEngine
{
    // ゲームの ID
    public string Id => "vanish";

    public IGameSession Start(int seed) => new Session(VanishState.Initial(new System.Random(seed).Next(2)));

    // 1 対局の局面を持ち、手を確かめて進める
    sealed class Session : IGameSession
    {
        readonly VanishRules _rules = new VanishRules();
        VanishState _state;

        // 対局を受け取る
        public Session(VanishState state) => _state = state;

        // 終わったか
        public bool IsOver => _state.Result.IsOver;

        // 勝敗
        public GameResult Result => _state.Result;

        // 今の手番の席
        public int CurrentPlayer => _state.CurrentPlayer;

        // 手のメッセージを読み、確かめて指す（保存用に整えた手も返す）
        public bool TryApply(int seat, string moveMessage, [NotNullWhen(true)] out string? normalizedMove)
        {
            normalizedMove = null;
            if (!VanishNetProtocol.TryDecodeMove(moveMessage, out var move)) return false;
            if (_state.Result.IsOver || _state.CurrentPlayer != seat || !_rules.IsLegal(_state, move)) return false;
            _state = _rules.ApplyMove(_state, move);
            normalizedMove = VanishNetProtocol.EncodeMove(move);
            return true;
        }

        // その席に送る局面
        public string SnapshotFor(int seat) => VanishNetProtocol.EncodeSnapshot(_state);
    }
}
