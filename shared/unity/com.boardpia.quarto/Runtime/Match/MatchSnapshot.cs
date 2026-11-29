using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.Quarto
{
    /// <summary>
    /// あるプレイヤーの画面に出す局面。クアルトには非公開情報が無いので局面そのものと視点を持つだけだが、
    /// View はこれだけを見て描画するので、CPU 戦でもオンライン戦でも同じ描画処理を使える。
    /// </summary>
    public sealed class MatchSnapshot
    {
        // 合法手を調べるためのルール
        static readonly QuartoRules Rules = new QuartoRules();

        // 局面と、だれから見たものか
        public QuartoState State { get; }
        public int Viewer { get; }

        // 局面の値をそのまま見せる近道
        public GameResult Result => State.Result;
        public EndReason EndReason => State.EndReason;
        public int CurrentPlayer => State.CurrentPlayer;
        public TurnPhase Phase => State.Phase;
        public int PieceInHand => State.PieceInHand;
        public int Ply => State.Ply;
        public QuartoMove? LastMove => State.LastMove;
        public IReadOnlyList<int> WinningLines => State.WinningLines;
        // 新しい対局の最初の局面か
        public bool IsNewGame => Ply == 0 && LastMove == null;
        // 自分の手番か
        public bool IsMyTurn => !Result.IsOver && CurrentPlayer == Viewer;

        public MatchSnapshot(QuartoState state, int viewer)
        {
            State = state;
            Viewer = viewer;
        }

        // 局面と視点から作る
        public static MatchSnapshot For(QuartoState state, int viewer) => new MatchSnapshot(state, viewer);

        /// <summary>自分の手番のときの合法手(相手の手番なら空)。</summary>
        public IReadOnlyList<QuartoMove> GetLegalMoves() =>
            IsMyTurn ? Rules.GetLegalMoves(State) : (IReadOnlyList<QuartoMove>)System.Array.Empty<QuartoMove>();

        // 自分の手番で、その手が合法か
        public bool IsLegal(QuartoMove move) => IsMyTurn && Rules.IsLegal(State, move);
    }
}
