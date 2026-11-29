using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BoardGames.Core;

namespace BoardGames.Geister.Online
{
    // 通信メッセージの種類
    public enum NetMessageKind
    {
        // 読み取れなかったもの
        Invalid,
        /// <summary>ホスト → ゲスト: 局面(ゲスト視点に伏せ済み)。</summary>
        Snapshot,
        /// <summary>ゲスト → ホスト: 指したい手。</summary>
        Move,
        /// <summary>双方向: もう一度対戦したい。</summary>
        Rematch,
    }

    /// <summary>
    /// 通信メッセージの文字列化。形式は "種類|版|本体"。
    /// Snapshot: S|1|viewer|current|ply|status|winner|reason|capturedId|lastMove|ghosts
    ///   lastMove = "-" または "id,fx,fy,tx,ty,escape(0/1)"
    ///   ghosts   = "id,owner,type,x,y,status" を ';' 区切り
    /// Move:     M|1|id,fx,fy,tx,ty,escape
    /// Rematch:  R|1
    /// </summary>
    public static class GeisterNetProtocol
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
        public static string EncodeSnapshot(MatchSnapshot s)
        {
            var sb = new StringBuilder(256);
            sb.Append("S|").Append(Version)
                .Append('|').Append(s.Viewer)
                .Append('|').Append(s.CurrentPlayer)
                .Append('|').Append(s.Ply)
                .Append('|').Append((int)s.Result.Status)
                .Append('|').Append(s.Result.Winner)
                .Append('|').Append((int)s.EndReason)
                .Append('|').Append(s.LastCapturedId)
                .Append('|').Append(s.LastMove.HasValue ? EncodeMoveBody(s.LastMove.Value) : "-")
                .Append('|');
            // おばけを「番号,持ち主,種類,x,y,居場所」で並べる（相手の種類は伏せたまま送る）
            var ghosts = s.View.Ghosts;
            for (int i = 0; i < ghosts.Count; i++)
            {
                var g = ghosts[i];
                if (i > 0) sb.Append(';');
                sb.Append(g.Id).Append(',').Append(g.Owner).Append(',').Append((int)g.Type).Append(',')
                    .Append(g.X).Append(',').Append(g.Y).Append(',').Append((int)g.Status);
            }
            return sb.ToString();
        }

        // 局面の文字を読み、値の範囲を確かめながら局面に戻す（おかしければ false）
        public static bool TryDecodeSnapshot(string message, out MatchSnapshot snapshot)
        {
            snapshot = null;
            if (KindOf(message) != NetMessageKind.Snapshot) return false;
            var p = message.Split('|');
            if (p.Length != 11) return false;
            if (!Int(p[2], out int viewer) || !Int(p[3], out int current) || !Int(p[4], out int ply) ||
                !Int(p[5], out int status) || !Int(p[6], out int winner) || !Int(p[7], out int reason) ||
                !Int(p[8], out int capturedId))
                return false;
            if (!IsPlayer(viewer) || !IsPlayer(current) || ply < 0 || ply > GeisterBoard.MaxPlies) return false;
            if (!Enum.IsDefined(typeof(GameStatus), status) || !Enum.IsDefined(typeof(EndReason), reason)) return false;

            // 直前の手（「-」ならなし）
            GeisterMove? lastMove = null;
            if (p[9] != "-")
            {
                if (!TryDecodeMoveBody(p[9], out var m)) return false;
                lastMove = m;
            }

            // おばけ 16 体を読む（盤上のおばけが盤の外にいたらおかしい）
            var ghosts = new List<Ghost>(16);
            foreach (var entry in p[10].Split(';'))
            {
                var f = entry.Split(',');
                if (f.Length != 6) return false;
                if (!Int(f[0], out int id) || !Int(f[1], out int owner) || !Int(f[2], out int type) ||
                    !Int(f[3], out int x) || !Int(f[4], out int y) || !Int(f[5], out int st))
                    return false;
                if (!IsPlayer(owner) || !Enum.IsDefined(typeof(GhostType), type) ||
                    !Enum.IsDefined(typeof(GhostStatus), st))
                    return false;
                if (st == (int)GhostStatus.OnBoard && !GeisterBoard.InBounds(x, y)) return false;
                ghosts.Add(new Ghost(id, owner, (GhostType)type, x, y, (GhostStatus)st));
            }
            if (ghosts.Count != GeisterBoard.GhostsPerPlayer * 2) return false;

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

            // 見えている局面を組み立てる
            var view = GeisterPlayerView.FromParts(ghosts, viewer, current, ply, lastMove);
            snapshot = new MatchSnapshot(view, result, (EndReason)reason, capturedId);
            return true;
        }

        // ---------- Move ----------

        // 手を文字にする
        public static string EncodeMove(GeisterMove m) => $"M|{Version}|{EncodeMoveBody(m)}";

        // 手の文字を読む（形がおかしければ false）
        public static bool TryDecodeMove(string message, out GeisterMove move)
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

        // 手の本体「番号,元x,元y,先x,先y,脱出」
        static string EncodeMoveBody(GeisterMove m) =>
            string.Join(",", m.GhostId, m.FromX, m.FromY, m.ToX, m.ToY, m.IsEscape ? 1 : 0);

        // 手の本体を読む
        static bool TryDecodeMoveBody(string body, out GeisterMove move)
        {
            move = default;
            var f = body.Split(',');
            if (f.Length != 6) return false;
            if (!Int(f[0], out int id) || !Int(f[1], out int fx) || !Int(f[2], out int fy) ||
                !Int(f[3], out int tx) || !Int(f[4], out int ty) || !Int(f[5], out int esc))
                return false;
            if (esc != 0 && esc != 1) return false;
            move = esc == 1 ? GeisterMove.Escape(id, fx, fy) : GeisterMove.Step(id, fx, fy, tx, ty);
            return true;
        }

        // 数字を読む（マイナスも読む）
        static bool Int(string s, out int value) =>
            int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

        // 席の番号として正しいか
        static bool IsPlayer(int p) => p == 0 || p == 1;
    }
}
