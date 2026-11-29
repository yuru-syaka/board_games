using System;

namespace BoardGames.Net
{
    /// <summary>
    /// テキストだけを送受信する接続。本物は WebSocketConnection、テストでは偽物に差し替える。
    /// 届いた出来事は Update() を呼んだときに通知する(呼んだスレッドで通知される)。
    /// </summary>
    public interface ITextSocket : IDisposable
    {
        // 今つながっているか
        SocketState State { get; }

        // つながったとき
        event Action Opened;
        // メッセージが届いたとき
        event Action<string> MessageReceived;
        /// <summary>切れた(理由。自分で閉じたときも呼ばれる)。</summary>
        event Action<string> Closed;

        // 接続を始める
        void Connect(string url);
        // 1 通送る（送れなければ false）
        bool Send(string message);
        // 自分から切る
        void Close();
        // 届いた出来事をまとめて通知する（毎フレーム呼ぶ）
        void Update();
    }
}
