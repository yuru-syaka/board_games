using System;
using System.Collections.Generic;
using System.Text;

namespace BoardGames.GhostPush
{
    /// <summary>マスの中身。おばけは持ち主と「親分」かどうかで 4 種類。</summary>
    public enum Cell
    {
        // 空き、P0 の子分・親分、P1 の子分・親分
        Empty = 0,
        Ghost0 = 1,
        Boss0 = 2,
        Ghost1 = 3,
        Boss1 = 4,
    }

    /// <summary>向き。dx, dy は PushBoard.Dx / Dy。y は 0 が P1 側(上)、4 が P0 側(下)。</summary>
    public enum Dir
    {
        // 上・右・下・左
        Up = 0,
        Right = 1,
        Down = 2,
        Left = 3,
    }

    /// <summary>
    /// 盤の決まりと、1 手で何が起きるか(押し出しの計算)。状態を持たない関数だけ。
    /// 盤は 5×5、マスの番号は y * 5 + x。墓穴は 1 つで、おばけのいないマスにある。
    /// </summary>
    public static class PushBoard
    {
        // 盤は 5×5、おばけは 1 人 5 体
        public const int Size = 5;
        public const int CellCount = Size * Size;
        public const int GhostsPerPlayer = 5;
        /// <summary>この数だけおばけを失うと負け(親分は 1 体で負け)。</summary>
        public const int LossLimit = 2;
        /// <summary>手数の上限(両者あわせて)。超えたら、失ったおばけが少ない方の勝ち。</summary>
        public const int MaxPlies = 120;
        /// <summary>墓穴やマスの外を表す番号。</summary>
        public const int OffBoard = -1;

        // 向きごとの x・y の進み方
        static readonly int[] DxTable = { 0, 1, 0, -1 };
        static readonly int[] DyTable = { -1, 0, 1, 0 };

        // 向きの進み方を引く
        public static int Dx(Dir d) => DxTable[(int)d];
        public static int Dy(Dir d) => DyTable[(int)d];

        // (x, y) とマス番号の変換、盤の中か
        public static int Index(int x, int y) => y * Size + x;
        public static int X(int index) => index % Size;
        public static int Y(int index) => index / Size;
        public static bool InBounds(int x, int y) => x >= 0 && x < Size && y >= 0 && y < Size;
        public static bool IsCell(int index) => index >= 0 && index < CellCount;

        /// <summary>index から d に 1 マス進んだマス。盤の外なら OffBoard。</summary>
        public static int Step(int index, Dir d)
        {
            int x = X(index) + Dx(d), y = Y(index) + Dy(d);
            return InBounds(x, y) ? Index(x, y) : OffBoard;
        }

        // 反対の向き
        public static Dir Opposite(Dir d) => (Dir)(((int)d + 2) % 4);

        // おばけか、親分か
        public static bool IsGhost(Cell c) => c != Cell.Empty;
        public static bool IsBoss(Cell c) => c == Cell.Boss0 || c == Cell.Boss1;

        /// <summary>おばけの持ち主(空きなら -1)。</summary>
        public static int OwnerOf(Cell c) => c == Cell.Ghost0 || c == Cell.Boss0 ? 0 : c == Cell.Ghost1 || c == Cell.Boss1 ? 1 : -1;

        // player の子分・親分のマスの中身
        public static Cell GhostOf(int player) => player == 0 ? Cell.Ghost0 : Cell.Ghost1;
        public static Cell BossOf(int player) => player == 0 ? Cell.Boss0 : Cell.Boss1;

        /// <summary>局面の鍵(マスと墓穴だけ。手番は含まない)。「直前の手を戻す」の判定に使う。</summary>
        public static string Key(IReadOnlyList<Cell> cells, int hole)
        {
            var sb = new StringBuilder(CellCount + 3);
            for (int i = 0; i < CellCount; i++) sb.Append((char)('0' + (int)cells[i]));
            sb.Append(':').Append(hole);
            return sb.ToString();
        }

        /// <summary>
        /// 手を指したら何が起きるかを計算する(合法かどうかは見ない。形が成り立たないときは false)。
        /// おばけの手: 動かすおばけの前に並んだおばけ(途切れるまで)を、まとめて 1 マス押す。
        /// 列の先が盤の外か墓穴なら、列のいちばん先のおばけが落ちる。
        /// 墓穴の手: 墓穴を空いたマスへ 1 マス動かす(押さない)。
        /// </summary>
        public static bool TrySimulate(IReadOnlyList<Cell> cells, int hole, PushMove move, out PushOutcome outcome)
        {
            // 元のマスが盤の中か確かめ、進む先を求める
            outcome = default;
            if (!IsCell(move.From)) return false;
            int to = Step(move.From, move.Dir);

            // 墓穴の手: 墓穴は空いたマスにだけ動ける
            if (move.Kind == MoveKind.Hole)
            {
                if (move.From != hole || to == OffBoard || cells[to] != Cell.Empty) return false;
                var next = Copy(cells);
                outcome = new PushOutcome(next, to, new[] { move.From }, Cell.Empty, OffBoard, false);
                return true;
            }

            // おばけの手: 動かすのは盤上のおばけ
            var mover = cells[move.From];
            if (!IsGhost(mover)) return false;
            // 自分から盤の外や墓穴へ歩くことはできない(押されて落ちるのはよい)
            if (to == OffBoard || to == hole) return false;

            // 押す列: 動かすおばけと、その前に続くおばけ
            var chain = new List<int> { move.From };
            int cur = to;
            while (cur != OffBoard && cur != hole && cells[cur] != Cell.Empty)
            {
                chain.Add(cur);
                cur = Step(cur, move.Dir);
            }
            // cur は列の先(空き・墓穴・盤の外)
            var board = Copy(cells);
            Cell fallen = Cell.Empty;
            int fallAt = OffBoard;
            bool intoHole = false;
            int last = chain[chain.Count - 1];
            // 列の先が盤の外か墓穴なら、列のいちばん先のおばけが落ちる
            if (cur == OffBoard || cur == hole)
            {
                fallen = board[last];
                fallAt = cur == hole ? hole : OffBoard;
                intoHole = cur == hole;
            }
            // 先頭から 1 マスずつずらす(落ちたおばけは盤から消える)
            for (int k = chain.Count - 1; k >= 0; k--)
            {
                int from = chain[k];
                int dest = Step(from, move.Dir);
                if (k == chain.Count - 1 && fallen != Cell.Empty)
                {
                    board[from] = Cell.Empty;
                    continue;
                }
                board[dest] = board[from];
                board[from] = Cell.Empty;
            }
            outcome = new PushOutcome(board, hole, chain.ToArray(), fallen, fallAt, intoHole);
            return true;
        }

        // 盤を写す
        internal static Cell[] Copy(IReadOnlyList<Cell> cells)
        {
            var a = new Cell[CellCount];
            for (int i = 0; i < CellCount; i++) a[i] = cells[i];
            return a;
        }

        /// <summary>そのプレイヤーの盤上のおばけの数。</summary>
        public static int CountOf(IReadOnlyList<Cell> cells, int player)
        {
            int n = 0;
            for (int i = 0; i < CellCount; i++) if (OwnerOf(cells[i]) == player) n++;
            return n;
        }

        /// <summary>親分のいるマス(いなければ -1)。</summary>
        public static int BossCell(IReadOnlyList<Cell> cells, int player)
        {
            var boss = BossOf(player);
            for (int i = 0; i < CellCount; i++) if (cells[i] == boss) return i;
            return -1;
        }
    }

    /// <summary>1 手の結果。Moved は動いたマス(押した順。墓穴の手なら墓穴の元の位置)。</summary>
    public readonly struct PushOutcome
    {
        // 動いたあとの盤と墓穴、動いたマス
        public readonly Cell[] Cells;
        public readonly int Hole;
        public readonly int[] Moved;
        /// <summary>落ちたおばけ(落ちなければ Empty)。</summary>
        public readonly Cell Fallen;
        /// <summary>落ちた先が墓穴ならそのマス、盤の外なら OffBoard。</summary>
        public readonly int FallAt;
        // 墓穴に落ちたか
        public readonly bool IntoHole;

        // 結果の値を覚える
        public PushOutcome(Cell[] cells, int hole, int[] moved, Cell fallen, int fallAt, bool intoHole)
        {
            Cells = cells;
            Hole = hole;
            Moved = moved;
            Fallen = fallen;
            FallAt = fallAt;
            IntoHole = intoHole;
        }
    }
}
