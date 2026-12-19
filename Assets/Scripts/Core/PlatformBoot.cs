using UnityEngine;

namespace NarrowEscape.Core
{
    /// <summary>
    /// 两个场景（MainMenu / Main）都会调用的一次性启动动作。
    ///
    /// Builda 的 RuntimeReady 必须"游戏起来的第一件事"就调，而且整个生命周期只该调一次；
    /// 现在主菜单是第一个场景，握手要在那里发生，进游戏场景时再调就是重复握手。
    /// 云存档同理：拉一次到内存，两边读的是同一份。
    /// </summary>
    public static class PlatformBoot
    {
        static bool _handshake;
        static bool _cloud;

        public static void Ensure()
        {
            if (!_handshake)
            {
                _handshake = true;
                Builda.BuildaSDK.RuntimeReady(r =>
                {
                    if (r != null && r.Ok) Debug.Log("[builda] runtime ready");
                });
            }

            if (!_cloud)
            {
                _cloud = true;
                GameState.FetchCloud();
            }
        }
    }
}
