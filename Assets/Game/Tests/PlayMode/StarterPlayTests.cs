using System.Collections;
using Cysharp.Threading.Tasks;
using Game.Bootstrap;
using Game.Features.Startup;
using HCGF.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer;

namespace Game.Tests.PlayMode
{
    public sealed class StarterPlayTests : IsolatedGameTest
    {
        [UnityTest]
        public IEnumerator BootInteractAndReload()
        {
            for (int pass = 0; pass < 2; pass++)
            {
                yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
                var scope = Object.FindObjectOfType<GameLifetimeScope>();
                var ui = scope.Container.Resolve<IUIService>();
                var end = Time.realtimeSinceStartup + 10;
                while (!ui.IsOpen<StartupPresenter>() && Time.realtimeSinceStartup < end) yield return null;
                Assert.IsTrue(ui.IsOpen<StartupPresenter>());
                var view = Object.FindObjectOfType<StartupView>();
                Assert.IsNotNull(view);
                Assert.IsTrue(view.GetComponentInChildren<UnityEngine.UI.Text>().text.Contains(Application.productName));
                Assert.IsNotNull(scope.Container.Resolve<HCGF.Save.ISaveService>());
                var shutdown = scope.ShutdownAsync();
                while (!shutdown.Status.IsCompleted() && Time.realtimeSinceStartup < end) yield return null;
                Assert.IsTrue(shutdown.Status.IsCompleted());
                shutdown.GetAwaiter().GetResult();
                if (scope) Object.Destroy(scope.gameObject);
                yield return null;
            }
        }
    }
}
