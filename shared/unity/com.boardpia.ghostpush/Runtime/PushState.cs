using System;
using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.GhostPush
{
    /// <summary>終わり方。</summary>
    public enum EndReason
    {
        None = 0,
        /// <summary>親分が落ちた。</summary>
        BossFell = 1,
        /// <summary>おばけを LossLimit 体失った。</summary>
        TwoFell = 2,
        /// <summary>手番の人に指せる手がない。</summary>
        NoMoves = 3,
        /// <summary>手数の上限。失ったおばけが少ない方の勝ち(同じなら引き分け)。</summary>
        TurnLimit = 4,
    }

    /// <summary>
    /// 対局の状態(不変)。隠す情報はないので、画面・CPU・通信にそのまま渡してよい。
    /// BackKey は「直前の手の前の局面」の鍵。手番の人は、この局面に戻す手を指せない(すぐ戻す手の禁止)。
    /// </summary>
    public sealed class PushState
    {
        // 盤と、両者が失ったおばけの数
        readonly Cell[] _cells;
        readonly int[] _lost;

        // 盤、墓穴、先手、手番の人、手数、結果、終わった理由、直前の手
        public IReadOnlyList<Cell> Cells => _cells;
        public int Hole { get; }
        public int FirstPlayer { get; }
        public int CurrentPlayer { get; }
        public int Ply { get; }
        public GameResult Result { get; }
        public EndReason EndReason { get; }
        public PushMove? LastMove { get; }
        /// <summary>直前の手で落ちたおばけ(落ちなければ Empty)。</summary>
        public Cell LastFallen { get; }
        /// <summary>直前の手の前の局面の鍵(最初の局面では空文字)。</summary>
        public string BackKey { get; }

        public PushState(IReadOnlyList<Cell> cells, int hole, int[] lost, int firstPlayer, int currentPlayer, int ply,
            GameResult result, EndReason endReason, PushMove? lastMove, Cell lastFallen, string backKey)
        {
            // 形を確かめてから写して覚える
            if (cells == null || cells.Count != PushBoard.CellCount) throw new ArgumentException("cells");
            if (!PushBoard.IsCell(hole) || cells[hole] != Cell.Empty) throw new ArgumentException("hole");
            if (lost == null || lost.Length != 2) throw new ArgumentException("lost");
            _cells = PushBoard.Copy(cells);
            _lost = (int[])lost.Clone();
            Hole = hole;
            FirstPlayer = firstPlayer;
            CurrentPlayer = currentPlayer;
            Ply = ply;
            Result = result;
            EndReason = endReason;
            LastMove = lastMove;
            LastFallen = lastFallen;
            BackKey = backKey ?? "";
        }

        // (x, y) の中身
        public Cell At(int x, int y) => _cells[PushBoard.Index(x, y)];

        /// <summary>失ったおばけの数。</summary>
        public int LostOf(int player) => _lost[player];

        // 親分がまだ盤上にいるか
        public bool BossAlive(int player) => PushBoard.BossCell(_cells, player) >= 0;

        // 今の局面の鍵
        public string Key => PushBoard.Key(_cells, Hole);

        // 失った数の写し
        internal int[] CopyLost() => (int[])_lost.Clone();

        /// <summary>手番の人の合法手(決着後や手番でなければ空)。</summary>
        public List<PushMove> GetLegalMoves(int player)
        {
            var moves = new List<PushMove>();
            if (Result.IsOver || player != CurrentPlayer) return moves;
            // 自分のおばけと墓穴について、4 方向の手を試す
            for (int i = 0; i < PushBoard.CellCount; i++)
            {
                bool mine = PushBoard.OwnerOf(_cells[i]) == player;
                if (!mine && i != Hole) continue;
                for (int d = 0; d < 4; d++)
                {
                    var m = mine ? PushMove.Ghost(i, (Dir)d) : PushMove.Hole(i, (Dir)d);
                    if (!PushBoard.TrySimulate(_cells, Hole, m, out var o)) continue;
                    if (BackKey.Length > 0 && PushBoard.Key(o.Cells, o.Hole) == BackKey) continue; // すぐ戻す手は禁止
                    moves.Add(m);
                }
            }
            return moves;
        }

        // 手番の人にとって合法か
        public bool IsLegal(PushMove move) => GetLegalMoves(CurrentPlayer).Contains(move);
    }
}
