using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using static Projector.Editor.SceneBuildUtility;

namespace Projector.Editor
{
    // The street front of a 1913 picture house at dusk, for the pitch video's opening (Graham's tour starts here):
    // a brick facade with cream pilasters and a gold cornice, "THE PICTURE HOUSE" across the top, a marquee over the
    // doors reading PROJECTOR ringed with bulbs in two alternating sets (so the video can chase them), the lobby's
    // framed PROJECTOR poster on each side of the doors, glowing door windows, two street lamps, a sidewalk and a
    // cobbled street. Video only: not in the build settings, so nothing here reaches the headset.
    // The facade's front is the plane z = 0, facing -z; the street runs along x.
    public static class TheaterExteriorBuilder
    {
        public const string ScenePath = "Assets/Scenes/TheaterExterior.unity";
        const string Folder = "Assets/Generated/Exterior";

        public const float FacadeWidth = 16f;
        public const float FacadeHeight = 7f;
        public static readonly Vector3 MarqueeCenter = new Vector3(0f, 3.5f, -0.9f);
        public static readonly Vector3 RightPosterCenter = new Vector3(5.5f, 1.9f, -0.03f);
        public static readonly Vector3 LeftPosterCenter = new Vector3(-5.5f, 1.9f, -0.03f);
        public static readonly Color Dusk = new Color(0.07f, 0.08f, 0.17f);

        [MenuItem("Projector/Build Theater Exterior Scene")]
        public static void BuildScene()
        {
            EnsureFolder("Assets/Generated");
            EnsureFolder(Folder);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Material brick = CreateMaterial(Folder, "FacadeBrick", new Color(0.32f, 0.11f, 0.08f), 0.12f, 0f);
            Material stone = CreateMaterial(Folder, "CreamStone", new Color(0.78f, 0.72f, 0.6f), 0.2f, 0f);
            Material darkStone = CreateMaterial(Folder, "DarkStone", new Color(0.12f, 0.11f, 0.1f), 0.15f, 0f);
            Material gold = CreateMaterial(Folder, "Gilt", new Color(0.62f, 0.47f, 0.2f), 0.55f, 0.6f);
            Material canopy = CreateMaterial(Folder, "MarqueeBody", new Color(0.08f, 0.07f, 0.07f), 0.4f, 0.3f);
            Material signBoard = CreateUnlitMaterial(Folder, "SignBoard", new Color(0.95f, 0.9f, 0.75f));
            Material doorWood = CreateWoodMaterial(Folder, "DoorWood", new Vector2(1f, 1f), new Color(0.45f, 0.25f, 0.15f), 0.3f);
            Material windowGlow = CreateUnlitMaterial(Folder, "WindowGlow", new Color(1f, 0.78f, 0.45f));
            Material brass = CreateMaterial(Folder, "Brass", new Color(0.7f, 0.55f, 0.25f), 0.7f, 0.9f);
            Material sidewalk = CreateMaterial(Folder, "Sidewalk", new Color(0.36f, 0.35f, 0.34f), 0.1f, 0f);
            Material street = CreateMaterial(Folder, "Cobbles", new Color(0.13f, 0.12f, 0.12f), 0.35f, 0f);
            Material ironwork = CreateMaterial(Folder, "Ironwork", new Color(0.04f, 0.045f, 0.05f), 0.4f, 0.6f);
            Material lampGlass = CreateUnlitMaterial(Folder, "LampGlass", new Color(1f, 0.85f, 0.55f));
            Material bulb = CreateUnlitMaterial(Folder, "MarqueeBulb", new Color(1f, 0.86f, 0.55f));
            Material neighbor = CreateMaterial(Folder, "NeighborBrick", new Color(0.1f, 0.08f, 0.09f), 0.1f, 0f);
            Material velvet = CreateMaterial(Folder, "PosterVelvet", new Color(0.32f, 0.05f, 0.06f), 0.2f, 0f);
            Material frameWood = CreateWoodMaterial(Folder, "PosterFrameWood", new Vector2(12f, 1f), new Color(0.5f, 0.42f, 0.38f), 0.12f);

            var root = new GameObject("Theater Exterior").transform;
            CreateStreet(root, sidewalk, street, darkStone);
            CreateFacade(root, brick, stone, darkStone, gold, neighbor);
            CreateDoors(root, doorWood, windowGlow, brass, darkStone);
            CreateMarquee(root, canopy, signBoard, gold, bulb);
            CreatePosters(root, frameWood, gold, velvet);
            CreateStreetLamp(root, "Lamp Left", new Vector3(-7.2f, 0f, -3.3f), ironwork, lampGlass);
            CreateStreetLamp(root, "Lamp Right", new Vector3(7.2f, 0f, -3.3f), ironwork, lampGlass);
            CreateLighting(root);

            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Dusk;
            camera.transform.SetPositionAndRotation(new Vector3(0f, 1.8f, -9.5f), Quaternion.LookRotation(new Vector3(0f, 3f, 0f) - new Vector3(0f, 1.8f, -9.5f)));

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("Theater exterior scene saved to " + ScenePath);
        }

        static void CreateStreet(Transform root, Material sidewalk, Material street, Material curb)
        {
            CreateCube("Sidewalk", root, new Vector3(0f, -0.05f, -2.1f), new Vector3(40f, 0.1f, 4.2f), sidewalk, false);
            CreateCube("Curb", root, new Vector3(0f, -0.05f, -4.25f), new Vector3(40f, 0.14f, 0.2f), curb, false);
            CreateCube("Street", root, new Vector3(0f, -0.18f, -12f), new Vector3(60f, 0.1f, 15.5f), street, false);
        }

        // The building: brick wall, plinth, four cream pilasters, a gilt cornice and the house name, with darker
        // neighbors either side so the theater reads as one front on a street.
        static void CreateFacade(Transform root, Material brick, Material stone, Material plinth, Material gold, Material neighbor)
        {
            CreateCube("Facade", root, new Vector3(0f, FacadeHeight / 2f, 0.3f), new Vector3(FacadeWidth, FacadeHeight, 0.6f), brick, false);
            CreateCube("Plinth", root, new Vector3(0f, 0.3f, -0.03f), new Vector3(FacadeWidth, 0.6f, 0.1f), plinth, false);
            CreateCube("Cornice", root, new Vector3(0f, FacadeHeight, -0.1f), new Vector3(FacadeWidth + 0.4f, 0.4f, 0.8f), gold, false);
            CreateCube("Frieze", root, new Vector3(0f, FacadeHeight - 0.45f, -0.04f), new Vector3(FacadeWidth, 0.5f, 0.12f), stone, false);
            foreach (var x in new[] { -7.4f, -3.4f, 3.4f, 7.4f })
            {
                CreateCube("Pilaster", root, new Vector3(x, 3.2f, -0.08f), new Vector3(0.55f, 6.2f, 0.2f), stone, false);
                CreateCube("Pilaster Cap", root, new Vector3(x, 6.25f, -0.12f), new Vector3(0.75f, 0.2f, 0.28f), gold, false);
            }

            var nameBoard = CreateWorldCanvas("House Name", root, new Vector2(2400f, 260f), null);
            Object.DestroyImmediate(nameBoard.GetComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>());
            nameBoard.transform.SetPositionAndRotation(new Vector3(0f, 5.45f, -0.03f), Quaternion.identity);
            nameBoard.transform.localScale = Vector3.one * 0.0026f;
            var name = CreateText("THE PICTURE HOUSE", nameBoard.transform, 200, new Color(0.95f, 0.78f, 0.38f));
            name.font = HeaderFont;
            SetFullSize(name.rectTransform);

            CreateCube("Neighbor Left", root, new Vector3(-FacadeWidth / 2f - 5f, 4.5f, 1f), new Vector3(10f, 9f, 2f), neighbor, false);
            CreateCube("Neighbor Right", root, new Vector3(FacadeWidth / 2f + 5f, 5.5f, 1f), new Vector3(10f, 11f, 2f), neighbor, false);
        }

        // Two pairs of wooden doors in a dark stone surround, each with a warm-lit glass panel and a brass push plate.
        static void CreateDoors(Transform root, Material wood, Material glass, Material brass, Material surround)
        {
            CreateCube("Door Surround", root, new Vector3(0f, 1.45f, -0.04f), new Vector3(5.2f, 2.9f, 0.08f), surround, false);
            foreach (var x in new[] { -1.85f, -0.65f, 0.65f, 1.85f })
            {
                CreateCube("Door", root, new Vector3(x, 1.25f, -0.09f), new Vector3(1.1f, 2.4f, 0.06f), wood, false);
                CreateCube("Door Window", root, new Vector3(x, 1.65f, -0.125f), new Vector3(0.7f, 1.0f, 0.01f), glass, false);
                // Near where each pair's doors meet.
                var pairCenter = Mathf.Sign(x) * 1.25f;
                CreateCube("Push Plate", root, new Vector3(x + Mathf.Sign(pairCenter - x) * 0.4f, 1.05f, -0.13f), new Vector3(0.08f, 0.3f, 0.01f), brass, false);
            }
            CreateCube("Transom", root, new Vector3(0f, 2.72f, -0.09f), new Vector3(4.6f, 0.3f, 0.01f), glass, false);
        }

        // The canopy over the doors with PROJECTOR on its front board, ringed with bulbs. Odd and even bulbs are two
        // meshes ("Marquee Bulbs A" and "B") so they can blink in turn.
        static void CreateMarquee(Transform root, Material body, Material board, Material gold, Material bulb)
        {
            var size = new Vector3(6.4f, 1.1f, 1.8f);
            CreateCube("Marquee", root, MarqueeCenter, size, body, false);
            CreateCube("Marquee Trim Top", root, MarqueeCenter + new Vector3(0f, size.y / 2f, -size.z / 2f), new Vector3(size.x + 0.1f, 0.08f, 0.1f), gold, false);
            CreateCube("Marquee Trim Bottom", root, MarqueeCenter + new Vector3(0f, -size.y / 2f, -size.z / 2f), new Vector3(size.x + 0.1f, 0.08f, 0.1f), gold, false);
            var front = MarqueeCenter + new Vector3(0f, 0f, -size.z / 2f - 0.01f);
            CreateCube("Marquee Board", root, front, new Vector3(5.4f, 0.7f, 0.01f), board, false);

            var sign = CreateWorldCanvas("Marquee Title", root, new Vector2(2000f, 260f), null);
            Object.DestroyImmediate(sign.GetComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>());
            sign.transform.SetPositionAndRotation(front + new Vector3(0f, 0f, -0.01f), Quaternion.identity);
            sign.transform.localScale = Vector3.one * 0.0026f;
            var title = CreateText("PROJECTOR", sign.transform, 200, new Color(0.12f, 0.05f, 0.04f));
            title.font = HeaderFont;
            SetFullSize(title.rectTransform);

            Mesh round = CreateRoundedBoxMesh(Folder + "/Bulb.asset", 2, 0.5f);
            var a = new List<CombineInstance>();
            var b = new List<CombineInstance>();
            const float spacing = 0.2f, bulbSize = 0.07f;
            var halfWidth = size.x / 2f - 0.15f;
            int across = Mathf.RoundToInt(halfWidth * 2f / spacing);
            for (int i = 0; i <= across; i++)
            {
                float x = -halfWidth + i * spacing;
                var list = i % 2 == 0 ? a : b;
                AddBulb(list, round, front + new Vector3(x, 0.45f, -0.04f), bulbSize);
                AddBulb(i % 2 == 0 ? b : a, round, front + new Vector3(x, -0.45f, -0.04f), bulbSize);
                // A row under the canopy, lighting the sidewalk in front of the doors.
                AddBulb(list, round, MarqueeCenter + new Vector3(x, -size.y / 2f - 0.04f, -0.4f), bulbSize);
            }
            CreateMeshObject("Marquee Bulbs A", root, CombineIntoMesh(Folder + "/MarqueeBulbsA.asset", a), bulb);
            CreateMeshObject("Marquee Bulbs B", root, CombineIntoMesh(Folder + "/MarqueeBulbsB.asset", b), bulb);
        }

        static void AddBulb(List<CombineInstance> bulbs, Mesh mesh, Vector3 position, float size)
            => bulbs.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.TRS(position, Quaternion.identity, Vector3.one * size) });

        // The lobby's framed PROJECTOR poster, hung either side of the doors and lit from above.
        static void CreatePosters(Transform root, Material frame, Material gold, Material velvet)
        {
            foreach (var (name, center) in new[] { ("Poster Right", RightPosterCenter), ("Poster Left", LeftPosterCenter) })
            {
                var poster = LandingBackdropBuilder.CreateFramedPoster(root, frame, gold, velvet);
                poster.name = name;
                poster.transform.SetPositionAndRotation(center, Quaternion.identity);
                var light = new GameObject(name + " Light").AddComponent<Light>();
                light.transform.SetParent(root);
                light.transform.SetPositionAndRotation(center + new Vector3(0f, 1.4f, -0.9f), Quaternion.LookRotation(center - (center + new Vector3(0f, 1.4f, -0.9f))));
                light.type = LightType.Spot;
                light.spotAngle = 70f;
                light.range = 4f;
                light.intensity = 4f;
                light.color = new Color(1f, 0.85f, 0.6f);
            }
        }

        static void CreateStreetLamp(Transform root, string name, Vector3 foot, Material iron, Material glass)
        {
            CreateCylinder(name + " Base", root, foot + new Vector3(0f, 0.25f, 0f), new Vector3(0.3f, 0.25f, 0.3f), Vector3.zero, iron, false);
            CreateCylinder(name + " Post", root, foot + new Vector3(0f, 1.9f, 0f), new Vector3(0.1f, 1.9f, 0.1f), Vector3.zero, iron, false);
            CreatePrimitive(PrimitiveType.Sphere, name + " Globe", root, foot + new Vector3(0f, 4f, 0f), Vector3.one * 0.45f, Vector3.zero, glass, false);
            CreateCylinder(name + " Cap", root, foot + new Vector3(0f, 4.27f, 0f), new Vector3(0.36f, 0.04f, 0.36f), Vector3.zero, iron, false);
            var light = new GameObject(name + " Light").AddComponent<Light>();
            light.transform.SetParent(root);
            light.transform.position = foot + new Vector3(0f, 3.9f, 0f);
            light.type = LightType.Point;
            light.range = 7f;
            light.intensity = 3f;
            light.color = new Color(1f, 0.8f, 0.5f);
        }

        // Dusk: a cool sky and ambient, a faint low moonlight, and warm light pooling under the marquee.
        static void CreateLighting(Transform root)
        {
            // The project's URP settings turn extra lights off on Quest, so the one directional light does the work: warm
            // spill from the marquee and lamps on the facade, over a cool dusk ambient. The point lights below only
            // show where extra lights are on.
            SetFlatAmbient(new Color(0.24f, 0.24f, 0.3f));
            CreateDirectionalLight("Marquee Spill", new Color(1f, 0.86f, 0.72f), 0.75f, new Vector3(30f, 15f, 0f)).transform.SetParent(root);
            var under = new GameObject("Marquee Glow").AddComponent<Light>();
            under.transform.SetParent(root);
            under.transform.position = MarqueeCenter + new Vector3(0f, -0.8f, -1.2f);
            under.type = LightType.Point;
            under.range = 6f;
            under.intensity = 4f;
            under.color = new Color(1f, 0.78f, 0.45f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Dusk;
            RenderSettings.fogStartDistance = 14f;
            RenderSettings.fogEndDistance = 40f;
        }
    }
}
