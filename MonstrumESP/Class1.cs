using System;
using System.Collections.Generic;
using System.Resources;
using System.Threading;
using UnityEngine;

namespace MonstrumESP
{
    public class Loader
    {
        private static GameObject _cheatRoot;

        public static void Init()
        {
            if (_cheatRoot == null)
            {
                _cheatRoot = new GameObject("Monstrum_ESP");
                _cheatRoot.AddComponent<ESPFeature>();
                UnityEngine.Object.DontDestroyOnLoad(_cheatRoot);
            }
        }

        public static void Unload()
        {
            if (_cheatRoot != null)
            {
                UnityEngine.Object.Destroy(_cheatRoot);
                _cheatRoot = null;
            }
        }
    }

    public class ESPFeature : MonoBehaviour
    {
        private class ESPNode
        {
            public Transform Trans;
            public GameObject GO;
            public string Name;
            public bool IsMonster;
        }

        private List<ESPNode> _renderList = new List<ESPNode>();
        private Camera _mainCamera;
        private float _lastUpdateCheck;
        private const float CheckInterval = 2.5f;

        private readonly string[] _ignoreList = new string[]
        {
            "GlowStick", "FlashLight", "Flash Light",
            "Note", "Glass", "Bottle", "Mug",
            "EggTimer", "RadioPrefab"
        };

        void Update()
        {
            if (_mainCamera == null) _mainCamera = Camera.main;

            if (Time.time - _lastUpdateCheck > CheckInterval)
            {
                UpdateObjectCache();
                _lastUpdateCheck = Time.time;
            }
        }

        void OnGUI()
        {
            if (_mainCamera == null) return;

            GUI.color = Color.green;
            GUI.Label(new Rect(10, 10, 300, 20), $"[Monstrum ESP] Targets: {_renderList.Count} | FPS: {(1.0f / Time.smoothDeltaTime):F0}");

            DrawESP();
        }

        void UpdateObjectCache()
        {
            var tempList = new List<ESPNode>();

            var allMonsters = Resources.FindObjectsOfTypeAll<Monster>();
            foreach (var m in allMonsters)
            {
                if (m != null && m.gameObject.scene.rootCount > 0)
                {
                    tempList.Add(new ESPNode
                    {
                        Trans = m.transform,
                        GO = m.gameObject,
                        Name = m.name,
                        IsMonster = true
                    });
                }
            }

            var allKeys = Resources.FindObjectsOfTypeAll<KeyItem>();
            foreach (var k in allKeys)
            {
                if (k != null && k.gameObject.scene.rootCount > 0)
                {
                    bool shouldIgnore = false;
                    foreach (var ignoreName in _ignoreList)
                    {
                        if (k.name.Contains(ignoreName)) { shouldIgnore = true; break; }
                    }
                    if (shouldIgnore) continue;

                    string finalName = k.name.Replace("(Clone)", "").Trim();

                    tempList.Add(new ESPNode
                    {
                        Trans = k.transform,
                        GO = k.gameObject,
                        Name = finalName,
                        IsMonster = false
                    });
                }
            }

            _renderList = tempList;
        }

        void DrawESP()
        {
            Vector3 camPos = _mainCamera.transform.position;

            foreach (var node in _renderList)
            {
                if (node.Trans == null) continue;

                Vector3 worldPos = node.Trans.position;
                float dist = Vector3.Distance(camPos, worldPos);

                if (dist > 200f && !node.IsMonster) continue;

                Vector3 screenPos = _mainCamera.WorldToScreenPoint(worldPos);

                if (screenPos.z > 0)
                {
                    float x = screenPos.x;
                    float y = Screen.height - screenPos.y;

                    string text = "";

                    if (node.IsMonster)
                    {
                        bool isActive = node.GO.activeInHierarchy;
                        GUI.color = isActive ? Color.red : new Color(1f, 0.5f, 0f);
                        string status = isActive ? "" : "[Hidden]";
                        text = $"☠️ {node.Name} {status} [{Mathf.Round(dist)}m]";
                    }
                    else
                    {
                        bool isActive = node.GO.activeInHierarchy;
                        string status = isActive ? "" : "[Hidden]";

                        GUI.color = isActive ? Color.cyan : Color.gray;
                        text = $"★ {node.Name} {status} [{Mathf.Round(dist)}m]";
                    }

                    GUI.Label(new Rect(x, y, 400, 20), text);
                }
            }
        }
    }
}