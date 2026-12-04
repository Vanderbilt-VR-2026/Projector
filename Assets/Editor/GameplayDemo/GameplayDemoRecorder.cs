using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Projector.Demo;

namespace Projector.EditorTools.Demo
{
    // Records the scripted videos for the pitch in the editor, frame by frame:
    //   Projector > Record Gameplay Demo   bot players building and racing in the theater   -> Builds/Demo/frames
    //   Projector > Record Team Intro      the four of us, split screen, outside the theater -> Builds/Demo/team
    //   Projector > Record Exterior Intro  Kevin's welcome outside the picture house       -> Builds/Demo/exterior
    //   Projector > Record Lobby Tour      Kevin's eyes at the concessions stand, hosting  -> Builds/Demo/lobby
    //   Projector > Record Pitch Stage     Kevin's eyes building the level with the team    -> Builds/Demo/stage
    //   Projector > Record Pitch Race      the race on the team's level, Kevin watching     -> Builds/Demo/race
    //   Projector > Record Pitch Results   the race again, then results, the rope, curtains -> Builds/Demo/results
    //   Projector > Record Pitch Tech      Kevin's eyes on how casting, scaling, light work -> Builds/Demo/tech
    //   Projector > Record Curtain Call    the devs on stage wave Kevin goodbye              -> Builds/Demo/curtain
    // From a shell:
    //   Unity -batchmode -projectPath . -executeMethod Projector.EditorTools.Demo.GameplayDemoRecorder.RecordFromCommandLine [-demoMode exterior|team|lobby|stage|tech|race|results|curtain] [-demoOutput <folder>]
    // Nothing here ships: the directors are compiled into the editor only, and only start when this asks for them.
    [InitializeOnLoad]
    public static class GameplayDemoRecorder
    {
        const string ActiveKey = "Projector.GameplayDemo.Active";
        const string OutputKey = "Projector.GameplayDemo.Output";
        const string ExitKey = "Projector.GameplayDemo.ExitWhenDone";
        const string ModeKey = "Projector.GameplayDemo.Mode";
        const string GameplayScene = "Assets/Scenes/ProjectorRoom.unity";
        const string Exterior = "exterior";
        const string Team = "team";
        const string Lobby = "lobby";
        const string Stage = "stage";
        const string Race = "race";
        const string Results = "results";
        const string Curtain = "curtain";
        const string Tech = "tech";
        const string LobbyScene = "Assets/Scenes/LandingMenu.unity";

        static GameplayDemoRecorder()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Projector/Record Gameplay Demo")]
        public static void RecordFromMenu() => Begin("gameplay", DefaultOutput("gameplay"), exitWhenDone: false);

        [MenuItem("Projector/Record Exterior Intro")]
        public static void RecordExteriorFromMenu() => Begin(Exterior, DefaultOutput(Exterior), exitWhenDone: false);

        [MenuItem("Projector/Record Team Intro")]
        public static void RecordTeamFromMenu() => Begin(Team, DefaultOutput(Team), exitWhenDone: false);

        [MenuItem("Projector/Record Lobby Tour")]
        public static void RecordLobbyFromMenu() => Begin(Lobby, DefaultOutput(Lobby), exitWhenDone: false);

        [MenuItem("Projector/Record Pitch Stage")]
        public static void RecordStageFromMenu() => Begin(Stage, DefaultOutput(Stage), exitWhenDone: false);

        [MenuItem("Projector/Record Pitch Race")]
        public static void RecordRaceFromMenu() => Begin(Race, DefaultOutput(Race), exitWhenDone: false);

        [MenuItem("Projector/Record Pitch Results")]
        public static void RecordResultsFromMenu() => Begin(Results, DefaultOutput(Results), exitWhenDone: false);

        [MenuItem("Projector/Record Pitch Tech")]
        public static void RecordTechFromMenu() => Begin(Tech, DefaultOutput(Tech), exitWhenDone: false);

        [MenuItem("Projector/Record Curtain Call")]
        public static void RecordCurtainFromMenu() => Begin(Curtain, DefaultOutput(Curtain), exitWhenDone: false);

        public static void RecordFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            var mode = "gameplay";
            string output = null;
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-demoOutput")
                    output = args[i + 1];
                if (args[i] == "-demoMode")
                    mode = args[i + 1];
            }
            Begin(mode, output ?? DefaultOutput(mode), exitWhenDone: true);
        }

        static string DefaultOutput(string mode) => Path.GetFullPath(mode == "gameplay" ? "Builds/Demo/frames" : "Builds/Demo/" + mode);

        static void Begin(string mode, string output, bool exitWhenDone)
        {
            if (Directory.Exists(output))
                Directory.Delete(output, true);
            Directory.CreateDirectory(output);
            if (mode == Exterior || mode == Team)
                Projector.Editor.TheaterExteriorBuilder.BuildScene(); // builds, saves and opens the scene
            else
                EditorSceneManager.OpenScene(mode == Lobby ? LobbyScene : GameplayScene);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetString(OutputKey, output);
            SessionState.SetString(ModeKey, mode);
            SessionState.SetBool(ExitKey, exitWhenDone);
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (!SessionState.GetBool(ActiveKey, false))
                return;

            var mode = SessionState.GetString(ModeKey, "gameplay");
            var output = SessionState.GetString(OutputKey, DefaultOutput(mode));
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                if (mode == Tech)
                {
                    var director = new GameObject("Pitch Tech").AddComponent<PitchTechDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
                else if (mode == Curtain)
                {
                    var director = new GameObject("Curtain Call").AddComponent<CurtainCallDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
                else if (mode == Results)
                {
                    var director = new GameObject("Pitch Results").AddComponent<PitchResultsDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
                else if (mode == Race)
                {
                    var director = new GameObject("Pitch Race").AddComponent<PitchRaceDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
                else if (mode == Stage)
                {
                    var director = new GameObject("Pitch Stage").AddComponent<PitchStageDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
                else if (mode == Lobby)
                {
                    var director = new GameObject("Lobby Tour").AddComponent<LobbyTourDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
                else if (mode == Team)
                {
                    var director = new GameObject("Team Intro").AddComponent<TeamIntroDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
                else if (mode == Exterior)
                {
                    var director = new GameObject("Exterior Intro").AddComponent<ExteriorIntroDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
                else
                {
                    var director = new GameObject("Gameplay Demo").AddComponent<GameplayDemoDirector>();
                    director.OutputFolder = output;
                    director.Finished += () => EditorApplication.ExitPlaymode();
                }
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetBool(ActiveKey, false);
                Debug.Log("Demo frames written to " + output);
                if (SessionState.GetBool(ExitKey, false))
                    EditorApplication.Exit(0);
            }
        }
    }
}
