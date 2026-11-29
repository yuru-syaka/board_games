using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BoardGames.Core;

namespace BoardGames.Vanish.Online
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
    /// Snapshot: S|1|current|ply|status|winner|reason|lastMove|vanished|line|order0|order1
    ///   lastMove = "-" または置いたマス
    ///   vanished = 直前の手で消えたマス(無ければ -1)
    ///   line     = "-" または "c0,c1,c2"
    ///   orderN   = プレイヤー N の盤上の駒のマスを古い順に ',' 区切り(無ければ "-")
    /// Move:     M|1|cell
    /// Rematch:  R|1
    /// </summary>
    public static class VanishNetProtocol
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
        public static string EncodeSnapshot(VanishState s)
        {
            var sb = new StringBuilder(64);
            sb.Append("S|").Append(Version)
                .Append('|').Append(s.CurrentPlayer)
                .Append('|').Append(s.Ply)
                .Append('|').Append((int)s.Result.Status)
                .Append('|').Append(s.Result.Winner)
                .Append('|').Append((int)s.EndReason)
                .Append('|').Append(s.LastMove.HasValue ? s.LastMove.Value.Cell.ToString(CultureInfo.InvariantCulture) : "-")
                .Append('|').Append(s.LastVanished)
                .Append('|').Append(s.WinningLine != null ? string.Join(",", s.WinningLine) : "-");
            // 各プレイヤーの駒のマスを古い順に並べる
            for (int p = 0; p < 2; p++)
            {
                var pieces = s.PiecesOf(p);
                sb.Append('|').Append(pieces.Count > 0 ? string.Join(",", pieces) : "-");
            }
            return sb.ToString();
        }

        // 局面の文字を読み、値の範囲を確かめながら局面に戻す（おかしければ false）
        public static bool TryDecodeSnapshot(string message, out VanishState state)
        {
            state = null;
            if (KindOf(message) != NetMessageKind.Snapshot) return false;
            var p = message.Split('|');
            if (p.Length != 12) return false;
            if (!Int(p[2], out int current) || !Int(p[3], out int ply) || !Int(p[4], out int status) ||
                !Int(p[5], out int winner) || !Int(p[6], out int reason) || !Int(p[8], out int vanished))
                return false;
            if (!IsPlayer(current) || ply < 0 || ply > VanishState.MaxPlies) return false;
            if (!Enum.IsDefined(typeof(GameStatus), status) || !Enum.IsDefined(typeof(EndReason), reason)) return false;
            if (vanished != VanishState.Empty && !IsCell(vanished)) return false;

            // 直前の手（「-」ならなし）
            VanishMove? lastMove = null;
            if (p[7] != "-")
            {
                if (!Int(p[7], out int cell) || !IsCell(cell)) return false;
                lastMove = VanishMove.Place(cell);
            }

            // そろった列（「-」ならなし）
            int[] line = null;
            if (p[9] != "-" && !TryDecodeLine(p[9], out line)) return false;

            // 両者の駒の並び（同じマスが 2 回出てきたらおかしい）
            var order = new int[2][];
            var used = new bool[VanishState.CellCount];
            for (int player = 0; player < 2; player++)
            {
                if (!TryDecodeOrder(p[10 + player], used, out order[player])) return false;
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

            state = new VanishState(order, current, ply, result, (EndReason)reason, lastMove, vanished, line);
            return true;
        }

        // ---------- Move ----------

        // 手を文字にする
        public static string EncodeMove(VanishMove m) => $"M|{Version}|{m.Cell}";

        // 手の文字を読む（形がおかしければ false）
        public static bool TryDecodeMove(string message, out VanishMove move)
        {
            move = default;
            if (KindOf(message) != NetMessageKind.Move) return false;
            var p = message.Split('|');
            if (p.Length != 3 || !Int(p[2], out int cell) || !IsCell(cell)) return false;
            move = VanishMove.Place(cell);
            return true;
        }

        // ---------- Rematch ----------

        // 再戦の希望の文字
        public static string EncodeRematch() => $"R|{Version}";

        // ---------- 内部 ----------

        // 駒の並び「c,c,c」を読む（「-」なら駒なし。3 体まで）
        static bool TryDecodeOrder(string body, bool[] used, out int[] order)
        {
            order = null;
            if (body == "-")
            {
                order = Array.Empty<int>();
                return true;
            }
            var f = body.Split(',');
            if (f.Length > VanishState.MaxPieces) return false;
            var cells = new List<int>(f.Length);
            foreach (var s in f)
            {
                if (!Int(s, out int c) || !IsCell(c) || used[c]) return false;
                used[c] = true;
                cells.Add(c);
            }
            order = cells.ToArray();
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
            foreach (var l in VanishState.Lines)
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

        // マスの番号として正しいか
        static bool IsCell(int c) => c >= 0 && c < VanishState.CellCount;
    }
}
