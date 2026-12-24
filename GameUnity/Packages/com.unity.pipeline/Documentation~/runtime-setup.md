---
uid: runtime-setup
---
# Introduction to the runtime Pipeline

Understand how the runtime server runs inside a built Player, which builds include it, and how to configure it.

> [!IMPORTANT]
> The runtime Pipeline is experimental and might change in future versions. It supports only Players for desktop platforms: Windows, macOS, and Linux.

The runtime server is the Pipeline server that runs inside a Player. This page covers the builds that include the Pipeline and the define constraints that control them, runtime server configuration, and security.

For instructions to enable the runtime server in a build, refer to [Run Pipeline in a development build](run-in-development-build.md).

## Builds that include the Pipeline

The **Project Settings** > **Pipeline** > **Runtime** section includes two toggles. The following table lists the builds that each toggle applies to.

| **Toggle** | **Builds it applies to** |
| :--- | :--- |
| **Enable in Development & Profiled Builds** | Builds that define `UNITY_INCLUDE_INSTRUMENTATION` or `ENABLE_PROFILER`. This includes development builds and, from Unity 6.6, builds with a Debug, Checked, or Instrumented managed-code variant. |
| **Enable in Release Builds** | All other builds. |

The two toggles are independent of each other. A project that has only **Enable in Release Builds** enabled produces release builds that include the Pipeline and development builds that don't.

A build whose toggle is off contains no Pipeline code. It excludes the following:

- The runtime assemblies `Unity.Pipeline` and `Unity.Pipeline.IlInterpreter`.
- The bundled Roslyn DLLs.
- `Unity.Pipeline.Attributes`, unless another assembly in the build references it, such as one that declares commands.

An IL2CPP build never includes the bundled Roslyn DLLs (`UnityPipeline.Microsoft.CodeAnalysis*`), so it can't compile or load code at runtime. It refuses `script eval` and `script.methodreload reload`. To change code in an IL2CPP Player, push it from the Editor with `script.methodreload reload_player`.

Each toggle controls a scripting define symbol for every installed build target. **Enable in Development & Profiled Builds** sets `ENABLE_RUNTIME_PIPELINE_DEV`, and **Enable in Release Builds** sets `ENABLE_RUNTIME_PIPELINE`. When either toggle changes, Unity recompiles the project. The toggles are the supported way to set these symbols. There's no need to add the symbols manually.

> [!IMPORTANT]
> A desktop release build that includes the Pipeline contains the runtime server. Any local process that can read the server's descriptor file can use the server to run code in the game. Turn on **Enable in Release Builds** only for builds that need the server, such as internal QA builds. When a build includes the server, the build logs a warning.

### Define constraints

A define constraint tells Unity to compile an assembly only when certain scripting define symbols are set. The runtime assemblies and the bundled Roslyn DLLs carry define constraints equivalent to:

```text
UNITY_EDITOR
  || (ENABLE_RUNTIME_PIPELINE_DEV && (UNITY_INCLUDE_INSTRUMENTATION || ENABLE_PROFILER))
  || (ENABLE_RUNTIME_PIPELINE     && !(UNITY_INCLUDE_INSTRUMENTATION || ENABLE_PROFILER))
```

A scripting define symbol can't differ between a development build and a release build of the same target. For this reason, each toggle has its own symbol, and the constraint pairs that symbol with a symbol that Unity sets for each build:

- In Unity 6.6 and later, Unity sets `UNITY_INCLUDE_INSTRUMENTATION` for the Debug, Checked, and Instrumented managed-code variants, but not for Release.
- In earlier versions, `UNITY_INCLUDE_INSTRUMENTATION` doesn't exist. Instead, `ENABLE_PROFILER` does the same job, because it follows the **Development Build** setting.

Because the constraint uses both symbols, it works in every supported Unity version without a version check.

If a build doesn't meet the constraint, Unity doesn't compile the Pipeline code into it, so nothing in the Player can start the runtime server.

## Runtime server configuration

The runtime settings are in **Project Settings** > **Pipeline** > **Runtime**. The **Window** > **Pipeline** > **Runtime Settings** menu item also opens them.

When a build includes the Pipeline, `RuntimePipelineBootstrap` creates the runtime driver automatically when the Player starts or when the Editor enters Play mode. The runtime driver doesn't need a GameObject or component in the scene.

Play mode follows the **Enable in Development & Profiled Builds** toggle, because Play mode behaves like a development build.

### Settings location

Unity stores the runtime settings in `ProjectSettings/Packages/com.unity.pipeline/RuntimePipelineConfig.json`. Like other project-wide settings, they live under `ProjectSettings/`, not `Assets/`.

Unity creates the file the first time a setting changes, either on the Runtime settings page or through a confirmed `settings.runtime_pipeline set` command. The Runtime settings page and the `settings.runtime_pipeline get` command show the default values but don't create the file. Until the file exists, builds use the default values.

Unity doesn't store the build toggles in this file. The toggles set scripting define symbols in the Player settings, and those symbols control whether a build compiles the Pipeline assemblies at all.

When either toggle is on, the Runtime settings page shows a persistent warning. The warning names the build types that include the runtime server, which can run code that other processes send to it.

### Settings
The following table describes the runtime settings and their default values.
| **Field** | **Default** | **Description** |
| :--- | :--- | :--- |
| `autoStart` | `true` | Starts the runtime server automatically when the Player starts. |
| `port` | `0` | Sets the port that the server listens on. If the value is `0`, the server uses the first free port from `7900` to `7949`. |
| `enableAuditLogging` | `true` | Logs remote requests for auditing. |
| `maxWorkItemsPerFrame` | `10` | Sets the maximum number of dispatcher work items that the server processes each frame. |

If you set `port` to a value outside the range from `7900` to `7999`, the build logs a warning, because the port might conflict with Editor servers, which use ports from `7800` to `7899`.

If `autoStart` is `false`, a script must start the server. For more information, refer to [Start and stop the server manually](run-in-development-build.md#start-and-stop-the-server-manually).

### Generated build-only assets

Each build generates two temporary assets under `Assets/Settings/Pipeline/Resources/` and deletes them when the build succeeds:

- `RuntimePipelineConfig.asset`: a copy of the current runtime settings that the Player reads at startup. The original settings file stays in `ProjectSettings/`.
- `RuntimePipelineBuildInfo.asset`: the method-reload allowlist. It contains absolute paths to `Assets/` and to each loaded package's location. The build records these paths because a running Player can't find the project layout on its own. `RuntimePipelineBootstrap` reads this asset at startup.

If `RuntimePipelineBuildInfo.asset` doesn't exist, for example in Play mode before the project's first build, the Player doesn't allow any method-reload roots. This isn't an error.

Neither asset belongs in source control. To exclude them, a project's `.gitignore` file can include the following lines:

```text
/Assets/Settings/Pipeline/Resources/RuntimePipelineConfig.asset*
/Assets/Settings/Pipeline/Resources/RuntimePipelineBuildInfo.asset*
```

A build that fails, cancels, or stops unexpectedly, such as when the Editor quits unexpectedly or is force quit, can leave either asset behind. Leftover assets are safe to delete. The next build also deletes them when it starts, before it packages anything. As a result, a leftover asset never ends up in a later Player, even one built with both toggles off.

### Method reload and code stripping

Method reload replaces the body of a method in a running Player without a new build. For more information, refer to [Reloading code](method-reload.md).

IL2CPP is a scripting backend that converts C# code to C++ at build time. An IL2CPP Player can't load newly compiled code, so Pipeline runs reloaded methods through an interpreter instead. The interpreter can call only the code that the build contains.

To reduce build size, Unity strips code that the build appears not to use. Pipeline doesn't change the project's stripping settings. For more information, refer to [Managed code stripping](https://docs.unity3d.com/Manual/managed-code-stripping.html).

When reloaded code calls a member that the build stripped, the reload response includes a warning. The reload still applies, but the call throws an exception if the code reaches it:

```text
… not in the binding and will throw if reached
```

A `link.xml` file lists code that the build keeps even if the code looks unused. The **Generate link.xml** button in **Project Settings** > **Pipeline** > **Runtime** > **Method Reload** and the `script.methodreload generate_link_xml` command both write `ProjectSettings/Packages/com.unity.pipeline/MethodReload.link.xml`. This file keeps all members of the following types:

- Every engine and package type that the game's assemblies reference.
- The game's own types.
- The types that the interpreter uses.
- The `[MethodReload]` targets.

The file never preserves whole engine modules or whole user assemblies, so the build can still strip types that the game doesn't use. To keep one of those types, add it to a `link.xml` file under `Assets/`.

The build applies the file to development builds only, and only when **Enable in Development & Profiled Builds** is enabled. The file is a snapshot of the code at the time you generate it. After larger code changes, select **Regenerate link.xml** to update the file. To remove the file and go back to the project's regular stripping, select **Delete link.xml**.

## Security

The runtime server has the same protections as the Editor server. For more information, refer to [Connectivity](connectivity.md).

The server has the following protections:

- The server binds only to the IPv4 loopback address (`http://127.0.0.1:<port>/`), so only clients on the same machine can reach it. Other machines on the network can't connect to it. Clients must connect to `127.0.0.1`. If a request sends `Host: localhost`, the server responds with `400`. For more information, refer to [Loopback-only binding](connectivity.md#loopback-only-binding).
- Every request must include the header `Authorization: Bearer <evalToken>`. The server generates the token at startup and publishes it in the runtime descriptor file.

> [!IMPORTANT]
> The server can evaluate code and reload methods in the running Player. A release build that includes the server lets any local process that can read the descriptor file run code in the game.

## Additional resources

- [Connectivity](connectivity.md)
- [Reloading code](method-reload.md)
- [Runtime commands](commands/runtime.md)
- [Run Pipeline in a development build](run-in-development-build.md)