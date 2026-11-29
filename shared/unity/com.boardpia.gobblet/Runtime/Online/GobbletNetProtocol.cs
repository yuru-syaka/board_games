using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BoardGames.Core;

namespace BoardGames.Gobblet.Online
{
    // 通信メッセージの種類
    public enum NetMessageKind
    {
        // 読み取れなかったもの
        Invalid,
        /// <summary>ホスト → ゲスト: 局面。</summary>
        Snapshot,
        /// <summary>ゲスト → ホスト: 指したい手。</summary>
        Move,
        /// <summary>双方向: もう一度対戦したい。</summary>
        Rematch,
    }

    /// <summary>
    /// 通信メッセージの文字列化。形式は "種類|版|本体"。完全情報ゲームなので局面はそのまま送る。
    /// Snapshot: S|1|current|ply|status|winner|reason|lastMove|line|stacks
    ///   lastMove = "-" または "from,size,to"
    ///   line     = "-" または "c0,c1,c2"
    ///   stacks   = 9 マス分を ';' 区切り。各マスは下→上に「持ち主 大きさ」の 2 桁を並べたもの(空マスは空文字)
    /// Move:     M|1|from,size,to
    /// Rematch:  R|1
    /// </summary>
    public static class GobbletNetProtocol
    {
        // メッセージの形の版（形を変えたら上げる）
        public const int Version = 1;

        // 先頭の 1 文字と版から、メッセージの種類を見分ける
        public static NetMessageKind KindOf(string message)
        {
            if (string.IsNullOrEmpty(message) || message.Length < 3 || message[1] != '|') return NetMessageKind.Invalid;
            // 「|」で区切り、版が合うか確かめる
            var parts = message.Split('|');
            if (parts.Length < 2 || parts[1] != Version.ToString(CultureInfo.InvariantCulture)) return NetMessageKind.Invalid;
            // 先頭の 1 文字が種類（S=局面、M=手、R=再戦）
            switch (message[0])
            {
                case 'S': return NetMessageKind.Snapshot;
                case 'M': return NetMessageKind.Move;
                case 'R': return NetMessageKind.Rematch;
                default: return NetMessageKind.Invalid;
            }
        }

        // ---------- Snapshot ----------

        // 局面を「|」区切りの文字にする
        public static string EncodeSnapshot(GobbletState s)
        {
            var sb = new StringBuilder(128);
            sb.Append("S|").Append(Version)
                .Append('|').Append(s.CurrentPlayer)
                .Append('|').Append(s.Ply)
                .Append('|').Append((int)s.Result.Status)
                .Append('|').Append(s.Result.Winner)
                .Append('|').Append((int)s.EndReason)
                .Append('|').Append(s.LastMove.HasValue ? EncodeMoveBody(s.LastMove.Value) : "-")
                .Append('|').Append(s.WinningLine != null ? string.Join(",", s.WinningLine) : "-")
                .Append('|');
            // マスごとに、下から「持ち主と大きさ」の 2 文字を並べ、マスは「;」で区切る
            for (int c = 0; c < GobbletState.CellCount; c++)
            {
                if (c > 0) sb.Append(';');
                foreach (var p in s.GetStack(c)) sb.Append(p.Owner).Append((int)p.Size);
            }
            return sb.ToString();
        }

        // 局面の文字を読み、値の範囲を確かめながら局面に戻す（おかしければ false）
        public static bool TryDecodeSnapshot(string message, out GobbletState state)
        {
            state = null;
            if (KindOf(message) != NetMessageKind.Snapshot) return false;
            var p = message.Split('|');
            if (p.Length != 10) return false;
            if (!Int(p[2], out int current) || !Int(p[3], out int ply) || !Int(p[4], out int status) ||
                !Int(p[5], out int winner) || !Int(p[6], out int reason))
                return false;
            if (!IsPlayer(current) || ply < 0 || ply > GobbletState.MaxPlies) return false;
            if (!Enum.IsDefined(typeof(GameStatus), status) || !Enum.IsDefined(typeof(EndReason), reason)) return false;

            // 直前の手（「-」ならなし）
            GobbletMove? lastMove = null;
            if (p[7] != "-")
            {
                if (!TryDecodeMoveBody(p[7], out var m)) return false;
                lastMove = m;
            }

            // そろった列（「-」ならなし）
            int[] line = null;
            if (p[8] != "-" && !TryDecodeLine(p[8], out line)) return false;

            var cells = p[9].Split(';');
            if (cells.Length != GobbletState.CellCount) return false;
            var stacks = new Piece[GobbletState.CellCount][];
            var counts = new int[6];
            // 各マスの積み重ねを読む（下から大きくなっているか、駒が多すぎないかも確かめる）
            for (int c = 0; c < cells.Length; c++)
            {
                string cell = cells[c];
                if (cell.Length % 2 != 0 || cell.Length > 6) return false;
                stacks[c] = new Piece[cell.Length / 2];
                for (int i = 0; i < stacks[c].Length; i++)
                {
                    int owner = cell[i * 2] - '0';
                    int size = cell[i * 2 + 1] - '0';
                    if (!IsPlayer(owner) || size < 0 || size > 2) return false;
                    if (i > 0 && size <= (int)stacks[c][i - 1].Size) return false;
                    if (++counts[owner * 3 + size] > GobbletState.PiecesPerSize) return false;
                    stacks[c][i] = new Piece(owner, (PieceSize)size);
                }
            }

            GameResult result;
            // 結果（勝ち・引き分け・続いている）を戻す
            switch ((GameStatus)status)
            {
                case GameStatus.Win:
                    if (!IsPlayer(winner)) return false;
                    result = GameResult.WinFor(winner);
                    break;
                case GameStatus.Draw:
                    result = GameResult.Draw;
                    break;
                default:
                    result = GameResult.Ongoing;
                    break;
            }

            state = new GobbletState(stacks, current, ply, result, (EndReason)reason, lastMove, line);
            return true;
        }

        // ---------- Move ----------

        // 手を文字にする
        public static string EncodeMove(GobbletMove m) => $"M|{Version}|{EncodeMoveBody(m)}";

        // 手の文字を読む（形がおかしければ false）
        public static bool TryDecodeMove(string message, out GobbletMove move)
        {
            move = default;
            if (KindOf(message) != NetMessageKind.Move) return false;
            var p = message.Split('|');
            return p.Length == 3 && TryDecodeMoveBody(p[2], out move);
        }

        // ---------- Rematch ----------

        // 再戦の希望の文字
        public static string EncodeRematch() => $"R|{Version}";

        // ---------- 内部 ----------

        // 手の本体「元,大きさ,先」
        static string EncodeMoveBody(GobbletMove m) => string.Join(",", m.From, (int)m.Size, m.To);

        // 手の本体を読み、範囲を確かめる
        static bool TryDecodeMoveBody(string body, out GobbletMove move)
        {
            move = default;
            var f = body.Split(',');
            if (f.Length != 3) return false;
            if (!Int(f[0], out int from) || !Int(f[1], out int size) || !Int(f[2], out int to)) return false;
            if (from < GobbletMove.FromHand || from >= GobbletState.CellCount) return false;
            if (size < 0 || size > 2 || to < 0 || to >= GobbletState.CellCount) return false;
            move = new GobbletMove(from, (PieceSize)size, to);
            return true;
        }

        // そろった列「c0,c1,c2」を読み、本当にある列か確かめる
        static bool TryDecodeLine(string body, out int[] line)
        {
            line = null;
            var f = body.Split(',');
            if (f.Length != 3) return false;
            var cells = new int[3];
            for (int i = 0; i < 3; i++)
                if (!Int(f[i], out cells[i])) return false;
            foreach (var l in GobbletState.Lines)
            {
                if (l[0] != cells[0] || l[1] != cells[1] || l[2] != cells[2]) continue;
                line = l;
                return true;
            }
            return false;
        }

        // 数字を読む（マイナスも読む）
        static bool Int(string s, out int value) =>
            int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

        // 席の番号として正しいか
        static bool IsPlayer(int p) => p == 0 || p == 1;
    }
}
