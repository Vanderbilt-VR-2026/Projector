using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Projector.Demo;

namespace Projector.EditorTools.Demo
{
    // Records a scripted gameplay demo (bot players building and racing) in the editor, frame by frame, to
    // Builds/Demo/frames. Projector > Record Gameplay Demo, or from a shell:
    //   Unity -batchmode -projectPath . -executeMethod Projector.EditorTools.Demo.GameplayDemoRecorder.RecordFromCommandLine
    // Nothing here ships: the director is compiled into the editor only, and only starts when this asks for it.
    [InitializeOnLoad]
    public static class GameplayDemoRecorder
    {
        const string ActiveKey = "Projector.GameplayDemo.Active";
        const string OutputKey = "Projector.GameplayDemo.Output";
        const string ExitKey = "Projector.GameplayDemo.ExitWhenDone";
        const string ScenePath = "Assets/Scenes/ProjectorRoom.unity";

        static GameplayDemoRecorder()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Projector/Record Gameplay Demo")]
        public static void RecordFromMenu() => Begin(DefaultOutput(), exitWhenDone: false);

        public static void RecordFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            var output = DefaultOutput();
            for (var i = 0; i < args.Length - 1; i++)
                if (args[i] == "-demoOutput")
                    output = args[i + 1];
            Begin(output, exitWhenDone: true);
        }

        static string DefaultOutput() => Path.GetFullPath("Builds/Demo/frames");

        static void Begin(string output, bool exitWhenDone)
        {
            if (Directory.Exists(output))
                Directory.Delete(output, true);
            Directory.CreateDirectory(output);
            EditorSceneManager.OpenScene(ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetString(OutputKey, output);
            SessionState.SetBool(ExitKey, exitWhenDone);
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (!SessionState.GetBool(ActiveKey, false))
                return;

            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                var director = new GameObject("Gameplay Demo").AddComponent<GameplayDemoDirector>();
                director.OutputFolder = SessionState.GetString(OutputKey, DefaultOutput());
                director.Finished += () => EditorApplication.ExitPlaymode();
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetBool(ActiveKey, false);
                Debug.Log("Gameplay demo frames written to " + SessionState.GetString(OutputKey, DefaultOutput()));
                if (SessionState.GetBool(ExitKey, false))
                    EditorApplication.Exit(0);
            }
        }
    }
}
