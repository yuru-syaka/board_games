using System;
using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.GhostPush
{
    /// <summary>
    /// ゴースト・プッシュのルール。仕様は docs/games/ghostpush.md(GhostPush プロジェクト)。
    /// 判定の順: 落ちたのが親分 → 落ちた人のおばけが LossLimit 体 → 次の人に手がない → 手数の上限。
    /// 1 手で落ちるのは多くても 1 体なので、両者が同時に負けることはない。
    /// </summary>
    public sealed class PushRules : IGameRules<PushState, PushMove>
    {
        // 手番の人の合法手
        public IReadOnlyList<PushMove> GetLegalMoves(PushState state) => state.GetLegalMoves(state.CurrentPlayer);

        // 合法手の一覧に入っていれば合法
        public bool IsLegal(PushState state, PushMove move) => state != null && state.IsLegal(move);

        // 結果は局面が持っている
        public GameResult GetResult(PushState state) => state.Result;

        public PushState ApplyMove(PushState state, PushMove move)
        {
            if (!IsLegal(state, move)) throw new ArgumentException($"Illegal move {move}", nameof(move));
            PushBoard.TrySimulate(state.Cells, state.Hole, move, out var o);

            // 手番の人と次の人、手数、失った数
            int p = state.CurrentPlayer;
            int next = 1 - p;
            int ply = state.Ply + 1;
            var lost = state.CopyLost();
            var result = GameResult.Ongoing;
            var reason = EndReason.None;

            // 落ちたら、持ち主の失った数を増やす（親分なら即負け、2 体目でも負け）
            if (o.Fallen != Cell.Empty)
            {
                int owner = PushBoard.OwnerOf(o.Fallen);
                lost[owner]++;
                if (PushBoard.IsBoss(o.Fallen))
                {
                    result = GameResult.WinFor(1 - owner);
                    reason = EndReason.BossFell;
                }
                else if (lost[owner] >= PushBoard.LossLimit)
                {
                    result = GameResult.WinFor(1 - owner);
                    reason = EndReason.TwoFell;
                }
            }

            // 次の局面を作る（戻す手の禁止のために、今の局面の鍵を覚えておく）
            var after = new PushState(o.Cells, o.Hole, lost, state.FirstPlayer, next, ply, result, reason, move, o.Fallen, state.Key);
            if (result.IsOver) return after;

            // 次の人に指せる手がなければ、指した側の勝ち
            if (after.GetLegalMoves(next).Count == 0)
                return With(after, GameResult.WinFor(p), EndReason.NoMoves);

            // 手数の上限: 失った数が少ない方の勝ち（同じなら引き分け）
            if (ply >= PushBoard.MaxPlies)
            {
                var limit = lost[0] == lost[1] ? GameResult.Draw : GameResult.WinFor(lost[0] < lost[1] ? 0 : 1);
                return With(after, limit, EndReason.TurnLimit);
            }
            return after;
        }

        // 結果と終わった理由だけを変えた局面
        static PushState With(PushState s, GameResult result, EndReason reason) =>
            new PushState(s.Cells, s.Hole, s.CopyLost(), s.FirstPlayer, s.CurrentPlayer, s.Ply, result, reason, s.LastMove,
                s.LastFallen, s.BackKey);
    }

    /// <summary>最初の局面。P0 は下の列(y=4)、P1 は上の列(y=0)。親分は列の真ん中。墓穴は盤の真ん中。</summary>
    public static class PushSetup
    {
        // 子分と親分を上下の列に並べ、墓穴を真ん中に置く
        public static PushState Create(int firstPlayer)
        {
            if (firstPlayer != 0 && firstPlayer != 1) throw new ArgumentOutOfRangeException(nameof(firstPlayer));
            var cells = new Cell[PushBoard.CellCount];
            for (int x = 0; x < PushBoard.Size; x++)
            {
                cells[PushBoard.Index(x, 4)] = x == 2 ? Cell.Boss0 : Cell.Ghost0;
                cells[PushBoard.Index(x, 0)] = x == 2 ? Cell.Boss1 : Cell.Ghost1;
            }
            return new PushState(cells, PushBoard.Index(2, 2), new int[2], firstPlayer, firstPlayer, 0, GameResult.Ongoing,
                EndReason.None, null, Cell.Empty, "");
        }

        // 先手をランダムに決めて始める
        public static PushState CreateRandom(Random rng) => Create((rng ?? new Random()).Next(2));
    }
}
