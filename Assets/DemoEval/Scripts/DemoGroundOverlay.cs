using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// 지면 위 원(채움 + 테두리)을 맵 오브젝트에 가려지지 않게 그린다.
    /// 깊이 검사 없이(ZTest Always) 반투명으로 맨 위에 그리므로 건물·나무·지형에 잘리지 않는다.
    /// </summary>
    public sealed class DemoGroundOverlay
    {
        private const int Segments = 96;
        private const int ZTestAlways = 8;

        private readonly GameObject _root;
        private readonly Mesh _fillMesh;
        private readonly Mesh _ringMesh;
        private readonly Material _fillMaterial;
        private readonly Material _ringMaterial;

        public DemoGroundOverlay(string name, int sortingOffset)
        {
            _root = new GameObject(name);
            _fillMesh = new Mesh { name = name + " Fill" };
            _ringMesh = new Mesh { name = name + " Ring" };
            _fillMaterial = CreateMaterial(sortingOffset);
            _ringMaterial = CreateMaterial(sortingOffset + 1);
            AddPart("Fill", _fillMesh, _fillMaterial);
            AddPart("Ring", _ringMesh, _ringMaterial);
            _root.SetActive(false);
        }

        /// <param name="fillAlpha">원 안쪽 투명도 (0이면 채우지 않음)</param>
        /// <param name="ringWidth">테두리 두께(m). 화면 크기에 맞춰 호출 쪽에서 정한다</param>
        public void Show(Vector3 center, float radius, Color color, float fillAlpha, float ringWidth)
        {
            if (radius <= 0f)
            {
                Hide();
                return;
            }
            _root.SetActive(true);
            _root.transform.position = center + Vector3.up * 0.05f;
            _fillMaterial.color = new Color(color.r, color.g, color.b, fillAlpha);
            _ringMaterial.color = new Color(color.r, color.g, color.b, Mathf.Max(color.a, 0.85f));
            BuildDisc(_fillMesh, radius);
            BuildRing(_ringMesh, Mathf.Max(0.01f, radius - ringWidth * 0.5f), radius + ringWidth * 0.5f);
        }

        public void Hide()
        {
            if (_root != null)
                _root.SetActive(false);
        }

        public void Destroy()
        {
            if (_root != null) Object.Destroy(_root);
            if (_fillMesh != null) Object.Destroy(_fillMesh);
            if (_ringMesh != null) Object.Destroy(_ringMesh);
            if (_fillMaterial != null) Object.Destroy(_fillMaterial);
            if (_ringMaterial != null) Object.Destroy(_ringMaterial);
        }

        private void AddPart(string partName, Mesh mesh, Material material)
        {
            var part = new GameObject(partName);
            part.transform.SetParent(_root.transform, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        // Hidden/Internal-Colored: 내장 단색 셰이더. URP에서도 그려지고 ZTest·블렌드를 속성으로 바꿀 수 있다.
        private static Material CreateMaterial(int sortingOffset)
        {
            Shader shader = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Sprites/Default");
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_ZTest", ZTestAlways);
            material.renderQueue = 4000 + sortingOffset; // Overlay
            return material;
        }

        private static void BuildDisc(Mesh mesh, float radius)
        {
            var vertices = new Vector3[Segments + 1];
            var triangles = new int[Segments * 3];
            vertices[0] = Vector3.zero;
            for (int i = 0; i < Segments; i++)
            {
                float angle = i * Mathf.PI * 2f / Segments;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = (i + 1) % Segments + 1;
            }
            mesh.Clear();
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
        }

        private static void BuildRing(Mesh mesh, float inner, float outer)
        {
            var vertices = new Vector3[Segments * 2];
            var triangles = new int[Segments * 6];
            for (int i = 0; i < Segments; i++)
            {
                float angle = i * Mathf.PI * 2f / Segments;
                var direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                vertices[i * 2] = direction * inner;
                vertices[i * 2 + 1] = direction * outer;
                int next = (i + 1) % Segments;
                int t = i * 6;
                triangles[t] = i * 2;
                triangles[t + 1] = i * 2 + 1;
                triangles[t + 2] = next * 2;
                triangles[t + 3] = next * 2;
                triangles[t + 4] = i * 2 + 1;
                triangles[t + 5] = next * 2 + 1;
            }
            mesh.Clear();
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
        }
    }
}
