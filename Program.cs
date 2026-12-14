// ============================================================================
// Monstrum ESP
// ----------------------------------------------------------------------------
// 作用：
//   注入到 Monstrum（Unity 5.x + Mono）游戏进程后，在屏幕上绘制怪物和
//   关键道具的位置、类型、距离，以及它们是否处于激活状态。
//
// 使用方式：
//   用 SharpMonoInjector 把编译出的 MonstrumESP.dll 注入游戏，
//   入口为：命名空间 MonstrumESP、类 Loader、方法 Init。
//
// 编译目标：net35
//   游戏自带的是 .NET 3.5 脚本运行时（mscorlib 2.0），
//   所以本 DLL 也必须以 net35 为目标，不能改成 net8/net11 等现代 .NET。
//
// 注意：
//   本项目的 OutputType 是 Library（类库），文件名 Program.cs 只是习惯命名，
//   不需要也不应该有 static Main 方法。
// ============================================================================

using System;
using System.Collections.Generic;
using UnityEngine;

namespace MonstrumESP
{
    /// <summary>
    /// 注入入口。
    /// 注入器只负责调用这里的静态方法，真正的功能挂在 ESPFeature 组件上。
    /// </summary>
    public class Loader
    {
        // 保存 ESP 的根 GameObject。
        // 用静态字段是为了防止重复调用 Init 时创建出多个 ESP 实例。
        private static GameObject _cheatRoot;

        /// <summary>
        /// 注入后由 SharpMonoInjector 调用（也可以在 UnityExplorer 里手动调用）。
        /// 创建一个常驻的 GameObject，把 ESPFeature 挂上去。
        /// </summary>
        public static void Init()
        {
            if (_cheatRoot == null)
            {
                // 新建一个空物体作为 ESP 的根节点
                _cheatRoot = new GameObject("Monstrum_ESP");

                // AddComponent 会立刻创建组件实例，并让它开始接收 Update/OnGUI
                _cheatRoot.AddComponent<ESPFeature>();

                // Unity 切换场景时会销毁场景里的对象；
                // DontDestroyOnLoad 让这个根对象跨场景保留，ESP 才不会在换关后消失。
                UnityEngine.Object.DontDestroyOnLoad(_cheatRoot);
            }
        }

        /// <summary>
        /// 卸载 ESP。
        /// Destroy 会销毁根对象，挂在上面的 ESPFeature 也会一起被销毁，
        /// 之后 Unity 不再调用它的 Update/OnGUI，屏幕上的文字下一帧就会消失。
        /// </summary>
        public static void Unload()
        {
            if (_cheatRoot != null)
            {
                UnityEngine.Object.Destroy(_cheatRoot);
                _cheatRoot = null;
            }
        }
    }

    /// <summary>
    /// ESP 功能本体。
    /// 继承 MonoBehaviour 后，Unity 会自动调用 Update（每帧）和 OnGUI（绘制 GUI）。
    /// </summary>
    public class ESPFeature : MonoBehaviour
    {
        /// <summary>
        /// 缓存下来的一个 ESP 目标。
        /// 场景里的对象很多，不能每帧都全场扫描；这里把需要绘制的目标缓存起来，
        /// 每隔 CheckInterval 秒重建一次列表。
        /// </summary>
        private class ESPNode
        {
            // 目标的 Transform，用来读取世界坐标
            public Transform Trans;

            // 目标的 GameObject，用来判断 activeInHierarchy（是否被隐藏/禁用）
            public GameObject GO;

            // 怪物组件。只有怪物节点会赋值，用来读取 IsMonsterActive；
            // 钥匙/道具节点为 null。
            public Monster MonsterComponent;

            // 显示在屏幕上的名字（中文类型名，例如“蛮兽”“汽油桶”）
            public string Name;

            // true = 怪物；false = 钥匙/关键道具。
            // 这个标记决定颜色、图标和距离限制。
            public bool IsMonster;
        }

        // 当前缓存的绘制列表。UpdateObjectCache 会整体替换它。
        private List<ESPNode> _renderList = new List<ESPNode>();

        // 主相机缓存。Camera.main 内部会按 "MainCamera" 标签查找相机，
        // 每帧调用有额外开销，所以找到后缓存起来。
        private Camera _mainCamera;

        // 上次刷新目标缓存的时间（Time.time，受游戏时间缩放影响）
        private float _lastUpdateCheck;

        // 目标缓存刷新间隔（秒）。
        // 太长会导致新出现的怪物/道具延迟显示，太短会增加场景扫描开销。
        private const float CheckInterval = 2.5f;

        // 需要忽略的 KeyItem 名称片段（兜底）。
        // 真正的关键道具用 KeyItem.type != None 判断；
        // 这里额外过滤一些普通杂物，避免屏幕太乱。匹配方式是 name.Contains(...)，区分大小写。
        private readonly string[] _ignoreList = new string[]
        {
            "GlowStick", "FlashLight", "Flash Light",
            "Note", "Glass", "Bottle", "Mug",
            "EggTimer", "RadioPrefab"
        };

        // 中文字体和标签样式。
        // Unity 默认的 IMGUI 字体是 Arial，Windows 上通常没有中文字形，
        // 直接画中文会变成方块，所以要从系统字体创建一个动态字体。
        private Font _chineseFont;
        private GUIStyle _labelStyle;

        /// <summary>
        /// 初始化中文字体和标签样式。
        /// 只在第一次 OnGUI 时创建，之后复用同一个 GUIStyle。
        /// </summary>
        private void EnsureGUIStyle()
        {
            if (_labelStyle != null) return;

            // 按优先级尝试常见中文字体；Windows 上一般会命中微软雅黑
            _chineseFont = Font.CreateDynamicFontFromOSFont(
                new string[] { "Microsoft YaHei", "SimHei", "SimSun", "Arial Unicode MS" }, 14);

            _labelStyle = new GUIStyle(GUI.skin.label);
            if (_chineseFont != null)
            {
                _labelStyle.font = _chineseFont;
            }
            _labelStyle.fontSize = 14;
        }

        /// <summary>
        /// 组件销毁时释放动态创建的系统字体，避免留下 Unity 对象。
        /// </summary>
        void OnDestroy()
        {
            if (_chineseFont != null)
            {
                UnityEngine.Object.Destroy(_chineseFont);
                _chineseFont = null;
            }
        }

        /// <summary>
        /// Unity 每帧调用一次。
        /// 这里只负责维护相机缓存和定时刷新目标列表，绘制逻辑放在 OnGUI 里。
        /// </summary>
        void Update()
        {
            // Camera.main 在相机不存在或未启用时返回 null，所以每帧都尝试重新获取。
            if (_mainCamera == null) _mainCamera = Camera.main;

            // 每 2.5 秒重新扫描一次场景
            if (Time.time - _lastUpdateCheck > CheckInterval)
            {
                UpdateObjectCache();
                _lastUpdateCheck = Time.time;
            }
        }

        /// <summary>
        /// Unity 的 IMGUI 回调，用来直接在屏幕上画文字。
        /// 没有相机时画了也没意义，直接返回。
        /// </summary>
        void OnGUI()
        {
            if (_mainCamera == null) return;

            // 第一次绘制时创建中文字体样式
            EnsureGUIStyle();

            // 左上角状态栏：当前缓存的目标数量 + FPS。
            // smoothDeltaTime 是平滑后的帧间隔，1 / 帧间隔 就是 FPS，
            // F0 表示格式化为不保留小数的数字。
            GUI.color = Color.green;
            GUI.Label(new Rect(10, 10, 300, 20), $"[Monstrum ESP] 目标: {_renderList.Count} | FPS: {(1.0f / Time.smoothDeltaTime):F0}", _labelStyle);

            // 绘制每个目标的标签
            DrawESP();
        }

        /// <summary>
        /// 扫描场景，重新构建 _renderList。
        /// 使用 Resources.FindObjectsOfTypeAll 而不是 Object.FindObjectsOfType，
        /// 因为前者能拿到未激活的对象，ESP 才能用 [未激活] 标出隐藏的怪物/道具。
        /// 代价是它也会返回 prefab 等资源对象，所以下面要过滤。
        /// </summary>
        void UpdateObjectCache()
        {
            // 先写到临时列表，最后整体替换，避免绘制逻辑遍历到一半列表被修改
            var tempList = new List<ESPNode>();

            // ================= 怪物 =================
            var allMonsters = Resources.FindObjectsOfTypeAll<Monster>();
            foreach (var m in allMonsters)
            {
                // m != null：Unity 重载了 ==，已销毁的对象会被判定为 null。
                // m.gameObject.scene.rootCount > 0：只保留场景里的实例；
                // prefab 资源不属于任何已加载场景，rootCount 为 0，会被排除。
                if (m != null && m.gameObject.scene.rootCount > 0)
                {
                    tempList.Add(new ESPNode
                    {
                        Trans = m.transform,
                        GO = m.gameObject,
                        MonsterComponent = m,
                        Name = GetMonsterName(m.MonsterType),
                        IsMonster = true
                    });
                }
            }

            // ================= 钥匙/关键道具 =================
            var allKeys = Resources.FindObjectsOfTypeAll<KeyItem>();
            foreach (var k in allKeys)
            {
                if (k != null && k.gameObject.scene.rootCount > 0)
                {
                    // KeyItem.type == None 表示这不是真正的关键道具，而是
                    // 荧光棒、手电、纸条、瓶子之类的普通杂物。
                    // 游戏自己的 EscapeChecker 也是用这个条件判断关键道具的。
                    if (k.type == KeyItem.KeyItemType.None) continue;

                    // 兜底：按名字再过滤一遍已知杂物
                    bool shouldIgnore = false;
                    foreach (var ignoreName in _ignoreList)
                    {
                        if (k.name.Contains(ignoreName)) { shouldIgnore = true; break; }
                    }
                    if (shouldIgnore) continue;

                    tempList.Add(new ESPNode
                    {
                        Trans = k.transform,
                        GO = k.gameObject,
                        Name = GetKeyItemName(k.type),
                        IsMonster = false
                    });
                }
            }

            // 用新列表替换旧列表
            _renderList = tempList;
        }

        /// <summary>
        /// 把怪物类型翻译成中文显示名。
        /// 使用 Monster.MonsterType 而不是 GameObject.name：
        /// 场景里可能同时存在 Brute/Hunter/Fiend 三个怪物对象，
        /// 只有一个是本局选中的，用 MonsterType 区分最稳定。
        /// </summary>
        private static string GetMonsterName(Monster.MonsterTypeEnum type)
        {
            switch (type)
            {
                case Monster.MonsterTypeEnum.Brute:
                    return "蛮兽";
                case Monster.MonsterTypeEnum.Hunter:
                    return "猎手";
                case Monster.MonsterTypeEnum.Fiend:
                    return "恶魔";
                default:
                    // 以后游戏新增怪物类型时，至少还能显示原始英文名
                    return type.ToString();
            }
        }

        /// <summary>
        /// 把 KeyItem.type 翻译成中文显示名。
        /// KeyItemType 是游戏固定的逃生物品类型；
        /// GameObject 名字可能会变成 "FuelCan Key Item: (0)"，不如 type 稳定。
        /// </summary>
        private static string GetKeyItemName(KeyItem.KeyItemType type)
        {
            switch (type)
            {
                case KeyItem.KeyItemType.Tape:
                    return "胶带";
                case KeyItem.KeyItemType.Pump:
                    return "打气筒";
                case KeyItem.KeyItemType.Spool:
                    return "线轴";
                case KeyItem.KeyItemType.HeadLights:
                    return "头灯";
                case KeyItem.KeyItemType.Battery:
                    return "电池";
                case KeyItem.KeyItemType.Welder:
                    return "焊枪";
                case KeyItem.KeyItemType.HelicopterKeys:
                    return "直升机钥匙";
                case KeyItem.KeyItemType.BoltCutters:
                    return "断线钳";
                case KeyItem.KeyItemType.FuelCan:
                    return "汽油桶";
                case KeyItem.KeyItemType.None:
                    return "无";
                default:
                    // 以后游戏新增道具类型时，至少还能显示原始英文名
                    return type.ToString();
            }
        }

        /// <summary>
        /// 把缓存里的每个目标从世界坐标转换到屏幕坐标，并绘制文字标签。
        /// </summary>
        void DrawESP()
        {
            // 相机位置，用来计算和目标之间的距离
            Vector3 camPos = _mainCamera.transform.position;

            foreach (var node in _renderList)
            {
                // 目标可能在两次扫描之间被销毁了，跳过
                if (node.Trans == null) continue;

                Vector3 worldPos = node.Trans.position;
                float dist = Vector3.Distance(camPos, worldPos);

                // 道具超过 200 米就不画，减少屏幕上的干扰；
                // 怪物不限制距离，方便提前发现。
                if (dist > 200f && !node.IsMonster) continue;

                // 世界坐标 -> 屏幕坐标。
                // 返回值的 z 表示目标到相机的深度：> 0 在相机前方，<= 0 在相机背后。
                Vector3 screenPos = _mainCamera.WorldToScreenPoint(worldPos);

                if (screenPos.z > 0)
                {
                    // Unity 的屏幕坐标原点在左下角，IMGUI 的原点在左上角，
                    // 所以 Y 坐标要翻转：y = 屏幕高度 - screenPos.y
                    float x = screenPos.x;
                    float y = Screen.height - screenPos.y;

                    string text = "";

                    if (node.IsMonster)
                    {
                        // 怪物：正常显示红色；未激活时用橙色并标注 [未激活]。
                        // activeInHierarchy 表示对象本身和父节点都没被禁用；
                        // IsMonsterActive 是游戏在 MonsterStarter.Spawn() 里设置的“已生成”标记。
                        bool isActive = node.GO.activeInHierarchy
                                        && node.MonsterComponent != null
                                        && node.MonsterComponent.IsMonsterActive;
                        GUI.color = isActive ? Color.red : new Color(1f, 0.5f, 0f);
                        string status = isActive ? "" : "[未激活]";
                        text = $"☠️ {node.Name} {status} [{Mathf.Round(dist)}m]";
                    }
                    else
                    {
                        // 道具：正常显示青色；未激活时灰色并标注 [未激活]。
                        bool isActive = node.GO.activeInHierarchy;
                        string status = isActive ? "" : "[未激活]";

                        GUI.color = isActive ? Color.cyan : Color.gray;
                        text = $"★ {node.Name} {status} [{Mathf.Round(dist)}m]";
                    }

                    // 在目标对应的屏幕位置画标签。
                    // 宽 400、高 20，文字过长会超出这个矩形，但 IMGUI 不会自动换行。
                    GUI.Label(new Rect(x, y, 400, 20), text, _labelStyle);
                }
            }
        }
    }
}
