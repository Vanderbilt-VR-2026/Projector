#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace Projector.Demo
{
    // Films the pitch's lobby scene through Graham's eyes (the LandingMenu scene), timed to the voice kit's cues. The
    // clip starts at 0:24 of the video, a second before his first line, fading up from the black of the exterior:
    //   0:25  G04 "Every show starts here, at the concessions stand. Smell that popcorn?"  walk up; the popcorn machine
    //   0:31  G05 "...These boards are the rules: build, project, race, play."             look up and along the posters
    //   0:38  G06 "I'll host. I share a six-letter code, and up to three friends join..."  HOST PRIVATE GAME; the code;
    //                                                                                       Jason, David, Franklin join
    //   0:46  G07 "Right on time. Let's find our seats."                                    START GAME; fade out (0:50)
    // Hosting needs Unity's online services, which a recording can't reach, so the menus are staged: the same pages
    // and the same text the real ones show, filled in by hand. Editor only: Projector > Record Lobby Tour.
    public class LobbyTourDirector : MonoBehaviour
    {
        public const float ClipStart = 24f; // where this clip sits in the finished video
        const string Code = "RHX4QJ";
        static readonly string[] Friends = { "Jason", "David", "Franklin" };

        // The landing backdrop's layout (LandingBackdropBuilder): the player starts at the origin facing +z.
        static readonly Vector3 Popcorn = new Vector3(2.5f, 1.55f, 3.45f);
        static readonly Vector3 Header = new Vector3(0f, 3.05f, 3.85f);
        static readonly float[] PosterX = { -2.85f, -0.95f, 0.95f, 2.85f };

        public string OutputFolder;
        public event Action Finished;

        DemoFilm film;
        DemoPuppet hands;
        Transform menuRoot, lobbyRoot;
        Text statusText, codeText, playersText;
        Button startButton;
        float start;

        void Start()
        {
            film = gameObject.AddComponent<DemoFilm>();
            film.OutputFolder = OutputFolder;
            film.Setup();
            hands = new DemoPuppet(0, "Graham", Vector3.zero, ExteriorIntroDirector.GrahamPink);
            hands.MakePov();
            film.BeforeRender += () =>
            {
                var eye = film.Camera.transform;
                hands.Follow(eye.position, eye.position + eye.forward * 2f);
                hands.Update(Time.deltaTime, eye);
            };

            var landing = FindFirstObjectByType<LandingMenu>(FindObjectsInactive.Include);
            menuRoot = Field<Transform>(landing, "menuRoot") ?? landing.transform.Find("Landing Menu");
            lobbyRoot = Field<Transform>(landing, "lobbyMenuRoot");
            statusText = Field<Text>(landing, "statusText");
            var lobby = Field<GameFoundMenu>(landing, "lobbyMenu");
            codeText = Field<Text>(lobby, "codeText");
            playersText = Field<Text>(lobby, "playerListText");
            startButton = Field<Button>(lobby, "startButton");
            // The menus are driven by hand from here on.
            landing.enabled = false;
            lobby.enabled = false;

            start = Time.time;
            StartCoroutine(Run());
        }

        static T Field<T>(object owner, string name) where T : class
            => owner?.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(owner) as T;

        // Seconds into the finished video.
        float VideoTime => ClipStart + Time.time - start;

        IEnumerator Until(float videoTime)
        {
            while (VideoTime < videoTime)
                yield return null;
        }

        IEnumerator Run()
        {
            yield return null;
            // The controller tutorial floats prompts by the hands, which aren't tracked in a recording.
            var tutorial = FindFirstObjectByType<Projector.Gameplay.ControlsTutorial>();
            if (tutorial != null)
                tutorial.gameObject.SetActive(false);

            // Fade up in the doorway at the back of the lobby.
            film.Cut(new Vector3(-0.7f, 1.62f, -2.2f), new Vector3(0.8f, 1.6f, 3.4f), 62f);
            film.Fade = 1f;
            for (var t = 0f; t < 1f; t += Time.deltaTime)
            {
                film.Fade = 1f - t;
                yield return null;
            }
            film.Fade = 0f;

            // G04: walk up to the counter, eyes on the popcorn machine.
            yield return Until(25.2f);
            film.Move(new Vector3(0.5f, 1.62f, 0.9f), Popcorn, 58f, 4.5f);

            // G05: up at the header, then along the four posters, one per word.
            yield return Until(31.2f);
            // From further back, so the menu at the counter doesn't cover the posters' lower edge.
            film.Move(new Vector3(0f, 1.62f, -0.6f), Header, 58f, 2.2f);
            var words = new[] { 34.4f, 35.4f, 36.4f, 37.3f };
            for (var i = 0; i < words.Length; i++)
            {
                yield return Until(words[i] - 0.3f);
                film.Move(new Vector3(PosterX[i] * 0.3f, 1.62f, -0.4f), new Vector3(PosterX[i], 3.05f, 3.85f), 34f, 0.7f);
            }

            // G06: down to the menu at the counter and host.
            yield return Until(38.2f);
            var menuCenter = menuRoot.position;
            film.Move(menuCenter + new Vector3(0f, 0.05f, -0.75f), menuCenter, 60f, 1.4f);
            yield return Until(39.6f);
            var host = FindButton(menuRoot, "HOST PRIVATE GAME");
            yield return Press(host);
            if (statusText != null)
                statusText.text = "Creating private game...";
            yield return Until(41.0f);
            if (statusText != null)
                statusText.text = "";
            menuRoot.gameObject.SetActive(false);
            lobbyRoot.gameObject.SetActive(true);
            codeText.text = "CODE: " + Code;
            startButton.gameObject.SetActive(true);
            startButton.interactable = false;
            ShowPlayers(0);
            var joins = new[] { 42.4f, 43.5f, 44.6f };
            for (var i = 0; i < joins.Length; i++)
            {
                yield return Until(joins[i]);
                ShowPlayers(i + 1);
            }
            yield return Until(45.3f);
            ShowPlayers(Friends.Length, everyoneConnected: true);
            startButton.interactable = true;

            // G07: start, then turn for the auditorium doors and fade.
            yield return Until(46.6f);
            yield return Press(startButton);
            yield return Until(47.6f);
            film.Move(new Vector3(-0.4f, 1.62f, 1.2f), new Vector3(-4.5f, 1.5f, 0.5f), 62f, 1.8f);
            yield return Until(48.4f);
            var fadeFrom = VideoTime;
            while (VideoTime < 50f)
            {
                film.Fade = Mathf.Clamp01((VideoTime - fadeFrom) / (50f - fadeFrom));
                yield return null;
            }
            film.Fade = 1f;
            Finished?.Invoke();
        }

        // The game-found page's text, as GameFoundMenu writes it for the host.
        void ShowPlayers(int joined, bool everyoneConnected = false)
        {
            var lines = new[] { "Graham  (host)  (you)" }.Concat(Friends.Take(joined));
            var text = string.Join("\n", lines) + "\n";
            if (!everyoneConnected)
                text += "\nConnecting players...";
            playersText.text = text;
        }

        static Button FindButton(Transform root, string label)
            => root.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.GetComponentInChildren<Text>(true)?.text == label);

        // Graham's right hand pokes the button, which flashes its pressed color.
        IEnumerator Press(Button button)
        {
            if (button == null)
                yield break;
            var rect = (RectTransform)button.transform;
            var face = rect.TransformPoint(rect.rect.center);
            var toward = (face - film.Camera.transform.position).normalized;
            hands.Busy = true;
            yield return hands.Reach(face - toward * 0.12f, 0.45f);
            yield return hands.Reach(face - toward * 0.01f, 0.12f);
            var graphic = button.targetGraphic;
            var normal = graphic != null ? graphic.color : Color.white;
            if (graphic != null)
                graphic.color = button.colors.pressedColor * normal;
            button.transform.localScale = Vector3.one * 0.95f;
            yield return hands.Reach(face - toward * 0.12f, 0.15f);
            button.transform.localScale = Vector3.one;
            if (graphic != null)
                graphic.color = normal;
            yield return hands.Reach(hands.RestHand, 0.4f);
            hands.Busy = false;
        }
    }
}
#endif
