using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Eden.Exhibition.Editor
{
    public sealed class ExhibitionBuild : IPostprocessBuildWithReport
    {
        private const string MenuPath = "Tools/Exhibition/전시 모드";
        private const string BuildMenuPath = "Tools/Exhibition/Windows 전시용 빌드";
        private const string PrefabPath = "Assets/Prefabs/System/ServerNetwork.prefab";
        private static ExhibitionConfig Config => AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath)
            ?.GetComponent<ExhibitionBotManager>()?.Config;
        private static string BotPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "Bots", "EdenBots.exe"));

        [MenuItem(MenuPath)]
        private static void Toggle()
        {
            var settings = new SerializedObject(Config);
            var enabled = settings.FindProperty("_enableExhibitionMode");
            enabled.boolValue = !enabled.boolValue;
            settings.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(settings.targetObject);
            Selection.activeObject = settings.targetObject;
        }

        [MenuItem(MenuPath, true)]
        private static bool ValidateToggle()
        {
            var config = Config;
            Menu.SetChecked(MenuPath, config != null && config.EnableExhibitionMode);
            return config != null;
        }

        [MenuItem(BuildMenuPath, true)]
        private static bool CanBuild() => Config?.EnableExhibitionMode == true && !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(BuildMenuPath)]
        private static void Build()
        {
            string path = EditorUtility.SaveFilePanel("Windows 전시용 빌드", "Builds", "EdEN", "exe");
            if (!string.IsNullOrEmpty(path)) BuildAt(path);
        }

        // 일반 빌드의 씬 순서를 바꾸지 않고 전시용은 닉네임 입력 화면부터 시작한다.
        internal static void BuildAt(string path)
        {
            if (!CanBuild()) throw new BuildFailedException("Play Mode를 종료하고 전시 모드를 켜세요.");
            RequireBot();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/MainScene.unity", "Assets/Scenes/CreateRoomScene.unity", "Assets/Scenes/GameScene.unity" },
                target = BuildTarget.StandaloneWindows64,
                locationPathName = path
            });
            if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException("Windows 전시용 빌드 실패");
        }

        private static void RequireBot()
        {
            if (!File.Exists(BotPath))
                throw new BuildFailedException("전시용 봇이 없습니다. Tests/Bots/Publish.ps1로 먼저 빌드하세요.");
        }

        public int callbackOrder => 0;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows64 || Config?.EnableExhibitionMode != true) return;
            RequireBot();
            string folder = Path.Combine(Path.GetDirectoryName(report.summary.outputPath), "Bots");
            Directory.CreateDirectory(folder);
            string output = Path.GetFullPath(Path.Combine(folder, "EdenBots.exe"));
            if (!string.Equals(BotPath, output, System.StringComparison.OrdinalIgnoreCase))
                File.Copy(BotPath, output, true);
        }
    }
}
