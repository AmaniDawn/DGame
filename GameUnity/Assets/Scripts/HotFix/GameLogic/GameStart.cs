using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cysharp.Threading.Tasks;
using GameLogic;
using DGame;
using GameProto;
using YooAsset;

#if ENABLE_OBFUZ
using Obfuz;
#endif

#pragma warning disable CS0436

/// <summary>
/// 热更DLL入口
/// </summary>
#if ENABLE_OBFUZ
[ObfuzIgnore(ObfuzScope.TypeName | ObfuzScope.MethodName)]
#endif
public partial class GameStart
{
    private static List<Assembly> m_hotfixAssembly;
    private static IMonoDriver s_driver;
    private static IResourceModule s_resources;

    public static void Entrance(object[] objects)
    {
        m_hotfixAssembly = (List<Assembly>)objects[0];
        GameEventLauncher.Init();
        UnbindLifecycle();
        s_resources = GameModule.ResourceModule;
        s_resources.DefaultPackageInvalidated += ConfigSystem.Instance.Reload;
        s_driver = GameModule.MonoDriver;
        s_driver.AddDestroyListener(OnDestroy);
        // HybridCLR 不支持的特性
        // RuntimeInitializeOnLoadMethodCollector.ExecuteMethods();
        DLogger.Warning("======= 看到此条日志代表你成功运行了热更新代码 =======");
        DLogger.Warning("======= Entrance GameStart =======");
        DLogger.Warning("======= 开始游戏 =======");
        InitLanguageSettings();
        StartGame();
    }

    private static void InitLanguageSettings()
    {
        ILocalizationModule localizationModule = GameModule.LocalizationModule;
        localizationModule.SetLocalizationHelper(new DGameLocalizationHelper());
        localizationModule.InitializeLanguage(s_resources.PlayMode == EPlayMode.EditorSimulateMode);
    }

    private static void StartGame()
    {
        Init().Forget();

        async UniTaskVoid Init()
        {
            // 初始化 Fantasy 网络模块
            await GameClient.Instance.InitAsync(m_hotfixAssembly);
            // 数据模块在 OnInit 订阅推送，首次连接之前就要准备好接收。
            DataCenterSys.Instance.Active();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }
    }

    private static void UnbindLifecycle()
    {
        s_driver?.RemoveDestroyListener(OnDestroy);
        s_driver = null;
        if (s_resources != null)
        {
            s_resources.DefaultPackageInvalidated -= ConfigSystem.Instance.Reload;
            s_resources = null;
        }
    }

    private static void OnDestroy()
    {
        UnbindLifecycle();
        SingletonSystem.Destroy();
        GameModule.Destroy();
        DLogger.Warning("====== Destroy GameStart =======");
    }

    public static Assembly GetAssembly(string assemblyName)
    {
        assemblyName = assemblyName.Replace(".dll", "");
        IEnumerable<Assembly> allAssemblies =
            Settings.UpdateSettings.Enable ? m_hotfixAssembly : AppDomain.CurrentDomain.GetAssemblies();
        return allAssemblies.First(assembly => assembly.FullName.Contains(assemblyName));
    }
}
