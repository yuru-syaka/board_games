using System;

namespace BoardGames.GhostLantern.Online
{
    /// <summary>
    /// サーバーとの文字列メッセージのやり取りだけを表す。WebSocket などの具体的な通信はこれを実装する。
    /// 送ったメッセージは順序どおり確実に届くことを前提とする。
    /// </summary>
    public interface IMatchTransport
    {
        // メッセージを 1 通送る
        void Send(string message);
        // メッセージが届いたとき
        event Action<string> MessageReceived;
    }
}
