---
uid: run-in-development-build
---
# Run Pipeline in a development build

Build a Player with the Pipeline runtime server enabled, then connect a client to control the Player.

The Pipeline server runs in development builds for desktop platforms: Windows, macOS, and Linux. A client connects to the server and drives the Player the same way it drives the Unity Editor.

> [!IMPORTANT]
> The runtime Pipeline is experimental and might change in future versions.

> [!IMPORTANT]
> A Player with the Pipeline server enabled runs a local HTTP server that can execute code in the Player. Only enable the server in development and QA builds. For more information, refer to [Introduction to the runtime Pipeline](runtime-setup.md#security).

When you enable the Pipeline server, a client can drive the Player the same way it drives the Unity Editor, for example to run commands or reload code. The server isn't included in builds by default, so you enable it in Project Settings before you build.

## Prerequisites

- The `unity` CLI, installed on the machine that runs the Player.
- The build support module for your target platform, installed with your Unity Editor.

## Enable the Pipeline server

To enable the Pipeline server in a built Player:

1. Navigate to Unity’s main menu and select, **Edit** > **Project Settings** > **Pipeline** > **Runtime**.
1. Enable the **Enable in Development & Profiled Builds** setting.

By default, **Auto Start** is on, so the server starts when the Player starts. **Port** is `0`, so the server uses the first free port from `7900` to `7949`.

## Build the Player

To build the Player:

1. Navigate to Unity’s main menu and select, **File** > **Build Profiles**.
1. Select the build profile for your platform. To create one, refer to [Build Profiles](https://docs.unity3d.com/Manual/build-profiles.html).
1. Enable **Development Build**.
1. Select **Build and Run** to start the Player.

When the Player starts, it launches the Pipeline server and writes a runtime descriptor file named `.unity-pipeline-runtime-port` next to the Player. This file contains the port the server is listening on and the token clients use to authenticate. On macOS, the file is at the root of the `.app` bundle.

## Connect a client to a Player

To connect a client to the Player, open a terminal on the same machine and run one of the following commands:

- To connect by the build's folder location:

  ```shell
  unity command --runtime-path "C:\Builds\MyGame" runtime status
  ```

  On macOS, use the path to the `.app` bundle, for example, `"/Users/me/Builds/MyGame.app"`.

- To connect by the Player's process name:

  ```shell
  unity command --runtime MyGame.exe runtime status
  ```

If the connection succeeds, the command returns the Player's status.

If you use your own client instead of the `unity` CLI, read the `port` and `evalToken` values from the runtime descriptor file, `.unity-pipeline-runtime-port`, and include the token in each request. For more information, refer to [Connectivity](connectivity.md).

## Start and stop the server manually

If you disable **Auto Start**, start and stop the server from your own code through the runtime driver, `RuntimePipelineBootstrap.Instance`. The following script starts the server when the component is enabled and stops the server when the component is disabled. The `#if` directive matches the Pipeline's own define constraint, so the script compiles only in builds that contain the Pipeline.

To start and stop the server from a script:

1. Create a script named `PipelineServerControl.cs` and add the following code:

   ```csharp
   #if UNITY_EDITOR || (ENABLE_RUNTIME_PIPELINE_DEV && (UNITY_INCLUDE_INSTRUMENTATION || ENABLE_PROFILER)) || (ENABLE_RUNTIME_PIPELINE && !(UNITY_INCLUDE_INSTRUMENTATION || ENABLE_PROFILER))
   using UnityEngine;
   using Unity.Pipeline;

   public class PipelineServerControl : MonoBehaviour
   {
       void OnEnable()
       {
           var driver = RuntimePipelineBootstrap.Instance;
           if (driver == null)
           {
               Debug.LogWarning("Pipeline runtime driver not found. Check that Enable in Development & Profiled Builds is on.");
               return;
           }
           driver.StartServer();
       }

       void OnDisable()
       {
           var driver = RuntimePipelineBootstrap.Instance;
           if (driver != null)
           {
               driver.StopServer();
           }
       }
   }
   #endif
   ```

1. Add the **Pipeline Server Control** component to a GameObject in a scene that loads when the Player starts.

When the Player starts and loads the scene, the component starts the Pipeline server. When the component is disabled or destroyed, the server stops.

## Additional resources

- [Connectivity](connectivity.md)
- [Reloading code](method-reload.md)
- [Runtime commands](commands/runtime.md)
- [Introduction to the runtime Pipeline](runtime-setup.md)
