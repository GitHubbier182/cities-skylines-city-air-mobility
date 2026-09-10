using System.Collections.Generic;
using UnityEngine;

namespace CityAirMobility
{
    internal static class FlyingCarVisuals
    {
        private const int VehicleCapacity = 65536;
        private const float CargoDroneGroundClearance = 0.42f;
        private const float CargoDroneCameraClearanceRadius = 2.25f;
        private static readonly int[] LastRenderedFrame = new int[VehicleCapacity];
        private static readonly GameObject[] CargoDroneRoots =
            new GameObject[VehicleCapacity];
        private static readonly Transform[][] CargoDroneRotors =
            new Transform[VehicleCapacity][];
        private static readonly bool[] CargoDroneVisualTracked =
            new bool[VehicleCapacity];
        private static readonly bool[] CargoDroneVisualListed =
            new bool[VehicleCapacity];
        private static readonly List<ushort> TrackedCargoDroneVisuals =
            new List<ushort>();

        private static Mesh _cubeMesh;
        private static Mesh _podMesh;
        private static Mesh _jetFinMesh;
        private static Mesh _cargoBodyMesh;
        private static Mesh _cargoPanelMesh;
        private static Mesh _cargoAccentMesh;
        private static Mesh _cargoLightMesh;
        private static Material _podMaterial;
        private static Material _fanMaterial;
        private static Material _cargoBodyMaterial;
        private static Material _cargoPanelMaterial;

        public static bool Render(
            RenderManager.CameraInfo cameraInfo,
            ushort vehicleId,
            ref Vehicle data,
            Vector3 position,
            Quaternion rotation,
            bool showFlightHardware,
            bool isCargoDrone)
        {
            if (cameraInfo == null || data.Info == null)
                return false;

            int frameStamp = Time.frameCount + 1;
            if (LastRenderedFrame[vehicleId] == frameStamp)
                return true;
            LastRenderedFrame[vehicleId] = frameStamp;

            if (isCargoDrone)
                return QueueCargoDrone(
                    cameraInfo,
                    vehicleId,
                    data.Info,
                    data.m_transferSize,
                    position,
                    UniversalFlyingCarController.LevelFlightRotation(rotation));
            else if (showFlightHardware)
                return QueueFlightHardware(
                    data.Info,
                    position,
                    UniversalFlyingCarController.VisualBankRotation(rotation));
            return true;
        }

        public static void Release()
        {
            if (_podMaterial != null)
                Object.Destroy(_podMaterial);
            if (_fanMaterial != null)
                Object.Destroy(_fanMaterial);
            if (_jetFinMesh != null)
                Object.Destroy(_jetFinMesh);
            if (_cargoBodyMesh != null)
                Object.Destroy(_cargoBodyMesh);
            if (_cargoPanelMesh != null)
                Object.Destroy(_cargoPanelMesh);
            if (_cargoAccentMesh != null)
                Object.Destroy(_cargoAccentMesh);
            if (_cargoLightMesh != null)
                Object.Destroy(_cargoLightMesh);
            if (_cargoBodyMaterial != null)
                Object.Destroy(_cargoBodyMaterial);
            if (_cargoPanelMaterial != null)
                Object.Destroy(_cargoPanelMaterial);
            for (int vehicleId = 1; vehicleId < VehicleCapacity; vehicleId++)
                ReleaseCargoDrone((ushort)vehicleId);
            _podMaterial = null;
            _fanMaterial = null;
            _cubeMesh = null;
            _podMesh = null;
            _jetFinMesh = null;
            _cargoBodyMesh = null;
            _cargoPanelMesh = null;
            _cargoAccentMesh = null;
            _cargoLightMesh = null;
            _cargoBodyMaterial = null;
            _cargoPanelMaterial = null;
            System.Array.Clear(LastRenderedFrame, 0, LastRenderedFrame.Length);
            System.Array.Clear(
                CargoDroneVisualTracked,
                0,
                CargoDroneVisualTracked.Length);
            System.Array.Clear(
                CargoDroneVisualListed,
                0,
                CargoDroneVisualListed.Length);
            TrackedCargoDroneVisuals.Clear();
        }

        public static void ReleaseCargoDrone(ushort vehicleId)
        {
            GameObject root = CargoDroneRoots[vehicleId];
            if (root != null)
                Object.Destroy(root);
            CargoDroneRoots[vehicleId] = null;
            CargoDroneRotors[vehicleId] = null;
            CargoDroneVisualTracked[vehicleId] = false;
            LastRenderedFrame[vehicleId] = 0;
        }

        public static void HideStaleCargoDrones()
        {
            int currentRenderStamp = Time.frameCount + 1;
            for (int index = TrackedCargoDroneVisuals.Count - 1;
                 index >= 0;
                 index--)
            {
                ushort vehicleId = TrackedCargoDroneVisuals[index];
                GameObject root = CargoDroneRoots[vehicleId];
                if (!CargoDroneVisualTracked[vehicleId] || root == null)
                {
                    TrackedCargoDroneVisuals.RemoveAt(index);
                    CargoDroneVisualListed[vehicleId] = false;
                    continue;
                }

                if (LastRenderedFrame[vehicleId] != currentRenderStamp
                    && root.activeSelf)
                {
                    root.SetActive(false);
                }
            }
        }

        private static bool QueueFlightHardware(
            VehicleInfo vehicleInfo,
            Vector3 position,
            Quaternion rotation)
        {
            EnsureResources();
            if (_cubeMesh == null
                || _podMesh == null
                || _jetFinMesh == null
                || _podMaterial == null
                || _fanMaterial == null
                || vehicleInfo.m_generatedInfo == null)
            {
                return false;
            }

            VehicleInfoGen generated = vehicleInfo.m_generatedInfo;
            Vector3 size = generated.m_size;
            float baseY = -generated.m_negativeHeight;
            float originalSide = size.x * 0.525f + 0.34f;
            float strutAnchor = size.x * 0.15f;
            float side = strutAnchor
                         + (originalSide - strutAnchor) * 0.81f;
            float foreAft = Mathf.Max(0.55f, size.z * 0.30f);
            float podHeight = baseY + 0.18f;
            bool camperVan = vehicleInfo.name != null
                              && vehicleInfo.name.StartsWith("Camper Van ");
            if (camperVan)
            {
                // The three vanilla camper bodies extend beyond their
                // generated lower-body envelope. Standard tucked-in hardware
                // is therefore hidden inside the tall side walls. Keep the
                // same four-pod design but place it visibly outside the
                // authored body bounds.
                side = Mathf.Max(side, size.x * 0.5f + 0.42f);
                foreAft = Mathf.Max(foreAft, size.z * 0.34f);
                podHeight = baseY + Mathf.Max(0.32f, size.y * 0.32f);
            }
            float flash = 0.45f + 0.55f * Mathf.Abs(
                Mathf.Sin(Time.time * 7.5f));
            SetFanGlow(flash);
            float rotorAngle = Mathf.Repeat(Time.time * 720f, 360f);
            Vector3[] offsets =
            {
                new Vector3(-side, podHeight, -foreAft),
                new Vector3(side, podHeight, -foreAft),
                new Vector3(-side, podHeight, foreAft),
                new Vector3(side, podHeight, foreAft)
            };
            int layer = vehicleInfo.m_prefabDataLayer;

            for (int i = 0; i < offsets.Length; i++)
            {
                float stalkAnchor =
                    Mathf.Sign(offsets[i].x) * strutAnchor;
                float stalkLength =
                    Mathf.Abs(offsets[i].x - stalkAnchor);
                Vector3 midpoint = new Vector3(
                    (offsets[i].x + stalkAnchor) * 0.5f,
                    offsets[i].y,
                    offsets[i].z);
                QueueMesh(
                    _cubeMesh,
                    _podMaterial,
                    layer,
                    position,
                    rotation,
                    midpoint,
                    new Vector3(stalkLength, 0.07f, 0.07f));

                QueueMesh(
                    _podMesh,
                    _podMaterial,
                    layer,
                    position,
                    rotation,
                    offsets[i],
                    new Vector3(0.46f, 0.10f, 0.46f));

                QueueMesh(
                    _podMesh,
                    _podMaterial,
                    layer,
                    position,
                    rotation,
                    offsets[i] + Vector3.up * 0.12f,
                    new Vector3(0.34f, 0.012f, 0.34f));

                Quaternion bladeRotation = Quaternion.Euler(
                    0f,
                    rotorAngle + i * 22.5f,
                    0f);
                QueueRotatedMesh(
                    _jetFinMesh,
                    _fanMaterial,
                    layer,
                    position,
                    rotation,
                    bladeRotation,
                    offsets[i] + Vector3.up * 0.145f,
                    new Vector3(0.44f, 0.65f, 0.44f));
                QueueMesh(
                    _podMesh,
                    _fanMaterial,
                    layer,
                    position,
                    rotation,
                    offsets[i] + Vector3.up * 0.15f,
                    new Vector3(0.09f, 0.035f, 0.09f));
            }
            return true;
        }

        private static bool QueueCargoDrone(
            RenderManager.CameraInfo cameraInfo,
            ushort vehicleId,
            VehicleInfo vehicleInfo,
            ushort nativeLoad,
            Vector3 position,
            Quaternion rotation)
        {
            float physicalScale =
                CargoDronePrefab.GetPhysicalScale(
                    vehicleInfo,
                    nativeLoad);
            Vector3 visualPosition =
                position
                + Vector3.up
                  * (CargoDroneGroundClearance * physicalScale);
            float cameraClearance =
                CargoDroneCameraClearanceRadius * physicalScale
                + Mathf.Max(0f, cameraInfo.m_near);
            if ((visualPosition - cameraInfo.m_position).sqrMagnitude
                < cameraClearance * cameraClearance)
            {
                GameObject existingRoot = CargoDroneRoots[vehicleId];
                if (existingRoot != null && existingRoot.activeSelf)
                    existingRoot.SetActive(false);
                return true;
            }

            EnsureResources();
            if (_cargoBodyMesh == null
                || _cargoPanelMesh == null
                || _cargoAccentMesh == null
                || _cargoLightMesh == null
                || _cargoBodyMaterial == null
                || _cargoPanelMaterial == null
                || _cubeMesh == null
                || _podMesh == null
                || _jetFinMesh == null
                || _podMaterial == null
                || _fanMaterial == null)
            {
                return false;
            }

            EnsureCargoDroneObject(vehicleId, vehicleInfo.m_prefabDataLayer);
            GameObject root = CargoDroneRoots[vehicleId];
            Transform[] rotors = CargoDroneRotors[vehicleId];
            if (root == null || rotors == null)
                return false;

            root.transform.localScale =
                new Vector3(physicalScale, physicalScale, physicalScale);
            root.transform.position = visualPosition;
            root.transform.rotation = rotation;
            if (!root.activeSelf)
                root.SetActive(true);

            float rotorAngle = Mathf.Repeat(Time.time * 720f, 360f);
            for (int i = 0; i < rotors.Length; i++)
            {
                if (rotors[i] != null)
                    rotors[i].localRotation =
                        Quaternion.Euler(0f, rotorAngle + i * 22.5f, 0f);
            }
            return true;
        }

        private static void EnsureCargoDroneObject(
            ushort vehicleId,
            int layer)
        {
            if (CargoDroneRoots[vehicleId] != null)
                return;

            GameObject root = new GameObject(
                "Flying Cargo Drone " + vehicleId);
            root.hideFlags = HideFlags.HideAndDontSave;
            root.layer = layer;

            CreateCargoPart(
                root.transform,
                "Scene-lit White Cargo Shell",
                _cargoBodyMesh,
                _cargoBodyMaterial,
                layer,
                new Vector3(0f, 0.18f, 0f),
                Quaternion.identity,
                new Vector3(1.8f, 0.75f, 2.6f));
            CreateCargoPart(
                root.transform,
                "Cargo Door Panels",
                _cargoPanelMesh,
                _cargoPanelMaterial,
                layer,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one);
            CreateCargoPart(
                root.transform,
                "Structural Spine Sensors and Door Seams",
                _cargoAccentMesh,
                _podMaterial,
                layer,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one);
            CreateCargoPart(
                root.transform,
                "Cyan Navigation Lighting",
                _cargoLightMesh,
                _fanMaterial,
                layer,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one);

            const float side = 1.15f;
            const float foreAft = 1.05f;
            const float anchorSide = 0.72f;
            Vector3[] offsets =
            {
                new Vector3(-side, -0.05f, -foreAft),
                new Vector3(side, -0.05f, -foreAft),
                new Vector3(-side, -0.05f, foreAft),
                new Vector3(side, -0.05f, foreAft)
            };
            Transform[] rotors = new Transform[offsets.Length];
            for (int i = 0; i < offsets.Length; i++)
            {
                float stalkAnchor = Mathf.Sign(offsets[i].x) * anchorSide;
                float stalkLength = Mathf.Abs(offsets[i].x - stalkAnchor);
                Vector3 midpoint = new Vector3(
                    (offsets[i].x + stalkAnchor) * 0.5f,
                    offsets[i].y,
                    offsets[i].z);
                CreateCargoPart(
                    root.transform,
                    "Pod Strut " + i,
                    _cubeMesh,
                    _podMaterial,
                    layer,
                    midpoint,
                    Quaternion.identity,
                    new Vector3(stalkLength, 0.055f, 0.055f));
                CreateCargoPart(
                    root.transform,
                    "Pod Housing " + i,
                    _podMesh,
                    _podMaterial,
                    layer,
                    offsets[i],
                    Quaternion.identity,
                    new Vector3(0.36f, 0.085f, 0.36f));
                CreateCargoPart(
                    root.transform,
                    "Pod Cap " + i,
                    _podMesh,
                    _podMaterial,
                    layer,
                    offsets[i] + Vector3.up * 0.10f,
                    Quaternion.identity,
                    new Vector3(0.27f, 0.010f, 0.27f));
                GameObject rotor = CreateCargoPart(
                    root.transform,
                    "Cyan Rotor " + i,
                    _jetFinMesh,
                    _fanMaterial,
                    layer,
                    offsets[i] + Vector3.up * 0.122f,
                    Quaternion.identity,
                    new Vector3(0.35f, 0.52f, 0.35f));
                rotors[i] = rotor == null ? null : rotor.transform;
                CreateCargoPart(
                    root.transform,
                    "Cyan Hub " + i,
                    _podMesh,
                    _fanMaterial,
                    layer,
                    offsets[i] + Vector3.up * 0.126f,
                    Quaternion.identity,
                    new Vector3(0.07f, 0.028f, 0.07f));
            }

            CargoDroneRoots[vehicleId] = root;
            CargoDroneRotors[vehicleId] = rotors;
            if (!CargoDroneVisualTracked[vehicleId])
            {
                CargoDroneVisualTracked[vehicleId] = true;
                if (!CargoDroneVisualListed[vehicleId])
                {
                    CargoDroneVisualListed[vehicleId] = true;
                    TrackedCargoDroneVisuals.Add(vehicleId);
                }
            }
        }

        private static GameObject CreateCargoPart(
            Transform parent,
            string name,
            Mesh mesh,
            Material material,
            int layer,
            Vector3 localPosition,
            Quaternion localRotation,
            Vector3 localScale)
        {
            if (mesh == null || material == null)
                return null;

            GameObject part = new GameObject(name);
            part.hideFlags = HideFlags.HideAndDontSave;
            part.layer = layer;
            part.transform.parent = parent;
            part.transform.localPosition = localPosition;
            part.transform.localRotation = localRotation;
            part.transform.localScale = localScale;
            MeshFilter filter = part.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return part;
        }

        private static void QueueMesh(
            Mesh mesh,
            Material material,
            int layer,
            Vector3 vehiclePosition,
            Quaternion vehicleRotation,
            Vector3 localPosition,
            Vector3 dimensions)
        {
            Matrix4x4 matrix = Matrix4x4.TRS(
                vehiclePosition + vehicleRotation * localPosition,
                vehicleRotation,
                dimensions);
            Graphics.DrawMesh(mesh, matrix, material, layer);
        }

        private static void QueueRotatedMesh(
            Mesh mesh,
            Material material,
            int layer,
            Vector3 vehiclePosition,
            Quaternion vehicleRotation,
            Quaternion localRotation,
            Vector3 localPosition,
            Vector3 dimensions)
        {
            Matrix4x4 matrix = Matrix4x4.TRS(
                vehiclePosition + vehicleRotation * localPosition,
                vehicleRotation * localRotation,
                dimensions);
            Graphics.DrawMesh(mesh, matrix, material, layer);
        }

        private static void EnsureResources()
        {
            if (_cubeMesh == null)
                _cubeMesh = GetPrimitiveMesh(PrimitiveType.Cube);
            if (_podMesh == null)
                _podMesh = GetPrimitiveMesh(PrimitiveType.Cylinder);
            if (_jetFinMesh == null)
                _jetFinMesh = CreateJetFinMesh();
            if (_cargoBodyMesh == null)
                _cargoBodyMesh = CreateCargoBodyMesh();
            if (_cargoPanelMesh == null)
                _cargoPanelMesh = CreateCargoPanelMesh();
            if (_cargoAccentMesh == null)
                _cargoAccentMesh = CreateCargoAccentMesh();
            if (_cargoLightMesh == null)
                _cargoLightMesh = CreateCargoLightMesh();

            if (_podMaterial != null
                && _fanMaterial != null
                && _cargoBodyMaterial != null
                && _cargoPanelMaterial != null)
                return;

            Shader solidShader = Shader.Find("Diffuse")
                                 ?? Shader.Find("Unlit/Color")
                                 ?? Shader.Find("Hidden/Internal-Colored");
            Shader cyanShader = Shader.Find("Standard")
                                ?? Shader.Find("Self-Illumin/Diffuse")
                                ?? Shader.Find("Unlit/Color")
                                ?? Shader.Find("Hidden/Internal-Colored");
            if (solidShader == null || cyanShader == null)
                return;

            _podMaterial = CreateMaterial(
                solidShader,
                new Color(0.06f, 0.08f, 0.10f, 1f));
            _fanMaterial = CreateEmissiveMaterial(
                cyanShader,
                new Color(0f, 1f, 1f, 1f));
            _cargoBodyMaterial = CreateMaterial(
                solidShader,
                new Color(0.92f, 0.94f, 0.96f, 1f));
            _cargoPanelMaterial = CreateMaterial(
                solidShader,
                new Color(0.70f, 0.74f, 0.78f, 1f));
        }

        private static Mesh CreateCargoBodyMesh()
        {
            const int sides = 16;
            float[] ringZ =
            {
                -0.50f, -0.475f, -0.405f, 0.34f, 0.425f, 0.48f, 0.50f
            };
            float[] ringScale =
            {
                0.22f, 0.68f, 1f, 1f, 0.90f, 0.56f, 0.20f
            };
            List<Vector3> vertices = new List<Vector3>(sides * ringZ.Length);
            List<int> triangles = new List<int>(sides * 6 * ringZ.Length);

            for (int ring = 0; ring < ringZ.Length; ring++)
            {
                for (int sideIndex = 0; sideIndex < sides; sideIndex++)
                {
                    float angle = sideIndex * Mathf.PI * 2f / sides;
                    vertices.Add(new Vector3(
                        Mathf.Cos(angle) * 0.5f * ringScale[ring],
                        Mathf.Sin(angle) * 0.5f * ringScale[ring],
                        ringZ[ring]));
                }
            }

            for (int ring = 0; ring < ringZ.Length - 1; ring++)
            {
                for (int sideIndex = 0; sideIndex < sides; sideIndex++)
                {
                    int next = (sideIndex + 1) % sides;
                    int a = ring * sides + sideIndex;
                    int b = ring * sides + next;
                    int c = (ring + 1) * sides + next;
                    int d = (ring + 1) * sides + sideIndex;
                    triangles.Add(a);
                    triangles.Add(c);
                    triangles.Add(b);
                    triangles.Add(a);
                    triangles.Add(d);
                    triangles.Add(c);
                }
            }

            for (int sideIndex = 1; sideIndex < sides - 1; sideIndex++)
            {
                triangles.Add(0);
                triangles.Add(sideIndex);
                triangles.Add(sideIndex + 1);
                int rear = (ringZ.Length - 1) * sides;
                triangles.Add(rear);
                triangles.Add(rear + sideIndex + 1);
                triangles.Add(rear + sideIndex);
            }

            Mesh mesh = new Mesh();
            mesh.name = "City Air Mobility Cargo Drone Body";
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateCargoPanelMesh()
        {
            List<Vector3> vertices = new List<Vector3>(48);
            List<int> triangles = new List<int>(72);
            AddBox(
                vertices,
                triangles,
                new Vector3(-0.907f, 0.18f, -0.02f),
                new Vector3(0.025f, 0.42f, 1.08f));
            AddBox(
                vertices,
                triangles,
                new Vector3(0.907f, 0.18f, -0.02f),
                new Vector3(0.025f, 0.42f, 1.08f));
            Mesh mesh = CreateCombinedMesh(
                "City Air Mobility Cargo Drone Door Panels",
                vertices,
                triangles);
            return mesh;
        }

        private static Mesh CreateCargoAccentMesh()
        {
            List<Vector3> vertices = new List<Vector3>(320);
            List<int> triangles = new List<int>(480);

            AddBox(
                vertices,
                triangles,
                new Vector3(0f, 0.59f, -0.02f),
                new Vector3(0.28f, 0.075f, 1.50f));
            AddBox(
                vertices,
                triangles,
                new Vector3(0f, -0.245f, 0.02f),
                new Vector3(0.52f, 0.09f, 1.72f));
            AddBox(
                vertices,
                triangles,
                new Vector3(0f, 0.15f, -1.315f),
                new Vector3(0.72f, 0.25f, 0.045f));
            AddBox(
                vertices,
                triangles,
                new Vector3(0f, 0.15f, 1.315f),
                new Vector3(0.62f, 0.30f, 0.045f));

            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                float x = sideIndex == 0 ? -0.923f : 0.923f;
                AddBox(
                    vertices,
                    triangles,
                    new Vector3(x, 0.18f, -0.56f),
                    new Vector3(0.018f, 0.49f, 0.028f));
                AddBox(
                    vertices,
                    triangles,
                    new Vector3(x, 0.18f, 0.52f),
                    new Vector3(0.018f, 0.49f, 0.028f));
                AddBox(
                    vertices,
                    triangles,
                    new Vector3(x, 0.425f, -0.02f),
                    new Vector3(0.018f, 0.028f, 1.10f));
                AddBox(
                    vertices,
                    triangles,
                    new Vector3(x, -0.065f, -0.02f),
                    new Vector3(0.018f, 0.028f, 1.10f));
            }

            return CreateCombinedMesh(
                "City Air Mobility Cargo Drone Structural Details",
                vertices,
                triangles);
        }

        private static Mesh CreateCargoLightMesh()
        {
            List<Vector3> vertices = new List<Vector3>(160);
            List<int> triangles = new List<int>(240);
            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                float x = sideIndex == 0 ? -0.938f : 0.938f;
                AddBox(
                    vertices,
                    triangles,
                    new Vector3(x, 0.10f, -0.02f),
                    new Vector3(0.014f, 0.055f, 0.88f));
            }
            AddBox(
                vertices,
                triangles,
                new Vector3(-0.28f, 0.15f, -1.342f),
                new Vector3(0.12f, 0.09f, 0.018f));
            AddBox(
                vertices,
                triangles,
                new Vector3(0.28f, 0.15f, -1.342f),
                new Vector3(0.12f, 0.09f, 0.018f));
            AddBox(
                vertices,
                triangles,
                new Vector3(0f, -0.298f, -0.55f),
                new Vector3(0.24f, 0.025f, 0.08f));
            AddBox(
                vertices,
                triangles,
                new Vector3(0f, -0.298f, 0.55f),
                new Vector3(0.24f, 0.025f, 0.08f));
            return CreateCombinedMesh(
                "City Air Mobility Cargo Drone Cyan Navigation Lights",
                vertices,
                triangles);
        }

        private static Mesh CreateCombinedMesh(
            string name,
            List<Vector3> vertices,
            List<int> triangles)
        {
            Mesh mesh = new Mesh();
            mesh.name = name;
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddBox(
            List<Vector3> vertices,
            List<int> triangles,
            Vector3 centre,
            Vector3 size)
        {
            int start = vertices.Count;
            Vector3 half = size * 0.5f;
            vertices.Add(centre + new Vector3(-half.x, -half.y, -half.z));
            vertices.Add(centre + new Vector3(half.x, -half.y, -half.z));
            vertices.Add(centre + new Vector3(half.x, half.y, -half.z));
            vertices.Add(centre + new Vector3(-half.x, half.y, -half.z));
            vertices.Add(centre + new Vector3(-half.x, -half.y, half.z));
            vertices.Add(centre + new Vector3(half.x, -half.y, half.z));
            vertices.Add(centre + new Vector3(half.x, half.y, half.z));
            vertices.Add(centre + new Vector3(-half.x, half.y, half.z));
            AddQuad(triangles, start, start + 1, start + 2, start + 3);
            AddQuad(triangles, start + 5, start + 4, start + 7, start + 6);
            AddQuad(triangles, start + 4, start, start + 3, start + 7);
            AddQuad(triangles, start + 1, start + 5, start + 6, start + 2);
            AddQuad(triangles, start + 3, start + 2, start + 6, start + 7);
            AddQuad(triangles, start + 4, start + 5, start + 1, start);
        }

        private static Mesh GetPrimitiveMesh(PrimitiveType primitiveType)
        {
            GameObject primitive = GameObject.CreatePrimitive(primitiveType);
            MeshFilter filter = primitive.GetComponent<MeshFilter>();
            Mesh mesh = filter == null ? null : filter.sharedMesh;
            Object.DestroyImmediate(primitive);
            return mesh;
        }

        private static Mesh CreateJetFinMesh()
        {
            const int bladeCount = 12;
            const int radialSegments = 4;
            const float rootRadius = 0.14f;
            const float tipRadius = 0.50f;
            const float rootHalfWidth = 0.060f;
            const float tipHalfWidth = 0.026f;
            const float halfThickness = 0.035f;
            const float sweepDegrees = 24f;

            List<Vector3> vertices = new List<Vector3>(
                bladeCount * (radialSegments + 1) * 4);
            List<int> triangles = new List<int>(
                bladeCount * radialSegments * 24);

            for (int blade = 0; blade < bladeCount; blade++)
            {
                int bladeStart = vertices.Count;
                float baseAngle = blade * 360f / bladeCount;
                for (int segment = 0; segment <= radialSegments; segment++)
                {
                    float t = segment / (float)radialSegments;
                    float radius = Mathf.Lerp(rootRadius, tipRadius, t);
                    float angle =
                        (baseAngle + sweepDegrees * t) * Mathf.Deg2Rad;
                    Vector3 radial = new Vector3(
                        Mathf.Cos(angle),
                        0f,
                        Mathf.Sin(angle));
                    Vector3 tangent = new Vector3(
                        -radial.z,
                        0f,
                        radial.x);
                    float halfWidth = Mathf.Lerp(
                        rootHalfWidth,
                        tipHalfWidth,
                        t);
                    Vector3 centre = radial * radius;
                    Vector3 left = centre - tangent * halfWidth;
                    Vector3 right = centre + tangent * halfWidth;
                    vertices.Add(left + Vector3.up * halfThickness);
                    vertices.Add(right + Vector3.up * halfThickness);
                    vertices.Add(left - Vector3.up * halfThickness);
                    vertices.Add(right - Vector3.up * halfThickness);
                }

                for (int segment = 0; segment < radialSegments; segment++)
                {
                    int a = bladeStart + segment * 4;
                    int b = a + 4;
                    AddQuad(triangles, a, b, b + 1, a + 1);
                    AddQuad(triangles, a + 3, b + 3, b + 2, a + 2);
                    AddQuad(triangles, a + 2, b + 2, b, a);
                    AddQuad(triangles, a + 1, b + 1, b + 3, a + 3);
                }

                int root = bladeStart;
                AddQuad(
                    triangles,
                    root + 2,
                    root,
                    root + 1,
                    root + 3);
                int tip = bladeStart + radialSegments * 4;
                AddQuad(
                    triangles,
                    tip,
                    tip + 2,
                    tip + 3,
                    tip + 1);
            }

            Mesh mesh = new Mesh();
            mesh.name = "City Air Mobility HD Cyan Jet Fins";
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddQuad(
            List<int> triangles,
            int a,
            int b,
            int c,
            int d)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
            triangles.Add(a);
            triangles.Add(c);
            triangles.Add(d);
        }

        private static Material CreateMaterial(Shader shader, Color colour)
        {
            Material material = new Material(shader);
            material.hideFlags = HideFlags.HideAndDontSave;
            material.color = colour;
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", colour);
            return material;
        }

        private static Material CreateEmissiveMaterial(
            Shader shader,
            Color colour)
        {
            Material material = new Material(shader);
            material.hideFlags = HideFlags.HideAndDontSave;
            material.color = colour;
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", colour);
            if (material.HasProperty("_Glossiness"))
                material.SetFloat("_Glossiness", 0.2f);
            if (material.HasProperty("_Metallic"))
                material.SetFloat("_Metallic", 0f);
            material.EnableKeyword("_EMISSION");
            if (material.HasProperty("_EmissionColor"))
            {
                material.SetColor(
                    "_EmissionColor",
                    new Color(
                        colour.r * 9f,
                        colour.g * 9f,
                        colour.b * 9f,
                        1f));
            }
            material.globalIlluminationFlags =
                MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return material;
        }

        private static void SetFanGlow(float intensity)
        {
            if (_fanMaterial == null)
                return;

            Color colour = new Color(0f, intensity, intensity, 1f);
            _fanMaterial.color = colour;
            if (_fanMaterial.HasProperty("_Color"))
                _fanMaterial.SetColor("_Color", colour);
            if (_fanMaterial.HasProperty("_EmissionColor"))
            {
                _fanMaterial.SetColor(
                    "_EmissionColor",
                    new Color(
                        0f,
                        intensity * 9f,
                        intensity * 9f,
                        1f));
            }
        }
    }
}
