using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// サイト（board_games/web/play/&lt;slug&gt;/）に置く WebGL ビルドを作る。
/// 正本は board_games リポジトリの unity/Editor/WebBuild.cs。各ゲームの Assets/Editor/ にコピーして使う。
/// ゲームごとの値は同じフォルダの WebBuildSettings.json に書く。
///
/// 実行例（Unity CLI）:
///   unity build &lt;project&gt; --target WebGL --execute-method WebBuild.Build --output-path &lt;board_games&gt;/web/play/&lt;slug&gt;
/// </summary>
public static class WebBuild
{
    // 使う WebGL のテンプレート（プロジェクトの BoardGames）
    const string TemplateName = "PROJECT:BoardGames";

    [Serializable]
    // WebBuildSettings.json の中身
    class Settings
    {
        public string title; // 画面上部に出すゲーム名（日本語可）
        public string page;  // web/games/ 以下の紹介ページのファイル名
    }

    // 設定を読み、WebGL の設定を整えてビルドする
    public static void Build()
    {
        // 出力先はコマンドラインの -buildOutput
        string output = Arg("-buildOutput");
        if (string.IsNullOrEmpty(output)) Fail("-buildOutput (--output-path) を指定してください。");

        // ゲームごとの設定（タイトルと紹介ページ）を読み、テンプレートに渡す
        string settingsPath = Path.Combine(Application.dataPath, "Editor", "WebBuildSettings.json");
        if (!File.Exists(settingsPath)) Fail($"{settingsPath} がありません。");
        var settings = JsonUtility.FromJson<Settings>(File.ReadAllText(settingsPath));

        PlayerSettings.WebGL.template = TemplateName;
        PlayerSettings.SetTemplateCustomValue("GAME_TITLE", settings.title);
        PlayerSettings.SetTemplateCustomValue("GAME_PAGE", settings.page);

        // Brotli で圧縮し、ブラウザ自身に展開させる（JS での展開より速く、gzip よりファイルが小さい）。
        // そのため S3 の Build/*.br には Content-Encoding: br が必要（infra/lib/play-stack.ts で付ける）。
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
        PlayerSettings.WebGL.decompressionFallback = false;
        // ファイル名にハッシュを付け、更新時に古いキャッシュが使われないようにする
        PlayerSettings.WebGL.nameFilesAsHashes = true;
        PlayerSettings.WebGL.dataCaching = true;

        // ビルドに入れるシーン（Build Settings で有効なもの）
        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length == 0) Fail("Build Settings に有効なシーンがありません。");

        // 前のビルドを消してから作る
        if (Directory.Exists(output)) Directory.Delete(output, true);

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = output,
            target = BuildTarget.WebGL,
            options = BuildOptions.None,
        });

        // 結果をログに出し、失敗なら終了コード 1
        Debug.Log($"[WebBuild] {report.summary.result}: {output} ({report.summary.totalSize / 1024 / 1024} MB, {report.summary.totalTime})");
        if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
    }

    // コマンドラインの引数の値を読む
    static string Arg(string name)
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // エラーをログに出して、Unity を終わらせる
    static void Fail(string message)
    {
        Debug.LogError("[WebBuild] " + message);
        EditorApplication.Exit(1);
        throw new InvalidOperationException(message);
    }
}
