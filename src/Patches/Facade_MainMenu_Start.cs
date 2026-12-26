using System.Collections;
using System.Linq;
using HarmonyLib;
using Death.App.MainMenu;
using UnityEngine;
using TMPro;
using Claw.UserInterface.Selection;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(Facade_MainMenu), "Start")]
    public class Facade_MainMenu_Start
    {
        private static System.Action? _pendingTransition;

        static void Postfix(Facade_MainMenu __instance)
        {
            __instance.StartCoroutine(InitializeAfterDelay(__instance));
        }

        private static IEnumerator InitializeAfterDelay(Facade_MainMenu facade)
        {
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
            
            EnsureManagersExist();
            CancelHubTransition();
            if (facade) AddMultiplayerButtons(facade);
        }

        private static void EnsureManagersExist()
        {
            if (Object.FindObjectOfType<MultiplayerManager>() != null) 
                return;

            var managerObject = new GameObject("MultiplayerManagers");
            Object.DontDestroyOnLoad(managerObject);
            managerObject.AddComponent<MultiplayerManager>();
            managerObject.AddComponent<MultiplayerUIManager>();
        }

        private static void AddMultiplayerButtons(Facade_MainMenu facade)
        {
            var buttonsList = Traverse.Create(facade).Field<SelectableList_MainMenuOption>("_buttons").Value;
            if (buttonsList == null || buttonsList.Selectables.Count == 0) return;

            var playButton = buttonsList.Selectables
                .FirstOrDefault(s => s.InteractionValue == MainMenuOption.Play);
            
            if (playButton == null) return;

            SetButtonTextPersistent(playButton.gameObject, "Single Player");
            
            CreatePersistentButton("Host Game", playButton, () => {
                if (EnterHubIfInSession(facade)) return;
                ArmHubTransition(facade);
                MultiplayerManager.Instance?.HostGame();
            });

            CreatePersistentButton("Quickplay", playButton, () => {
                if (EnterHubIfInSession(facade)) return;
                ArmHubTransition(facade);
                MultiplayerManager.Instance?.QuickPlay();
            });
        }
        
        private static bool EnterHubIfInSession(Facade_MainMenu facade)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession) return false;

            EnterHub(facade);
            return true;
        }

        private static void CancelHubTransition()
        {
            var mp = MultiplayerManager.Instance;
            if (mp != null && _pendingTransition != null) mp.OnSessionReady -= _pendingTransition;
            _pendingTransition = null;
        }

        private static void EnterHub(Facade_MainMenu facade)
        {
            if (!facade) return;

            try
            {
                Traverse.Create(facade).Method("OnStartClick").GetValue();
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogWarning(
                    $"[MainMenu] Could not start hub transition: {e.Message}");
            }
        }

        private static void ArmHubTransition(Facade_MainMenu facade)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || facade == null) return;

            CancelHubTransition();
            _pendingTransition = () =>
            {
                CancelHubTransition();
                EnterHub(facade);
            };
            mp.OnSessionReady += _pendingTransition;
        }

        private static void CreatePersistentButton(string text, 
            ClawSelectable<MainMenuOption> template, System.Action action)
        {
            var newButton = Object.Instantiate(template.gameObject, template.transform.parent);
            newButton.name = $"{text} Button";
            
            newButton.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
            
            SetButtonTextPersistent(newButton, text);
            
            var selectable = newButton.GetComponent<ClawSelectable<MainMenuOption>>();
            if (selectable)
            {
                selectable.OnClickEv.RemoveAllListeners();
                selectable.OnClickEv.AddListener(_ => action?.Invoke());
            }
        }

        private static void SetButtonTextPersistent(GameObject button, string text)
        {
            var textComp = button.GetComponentInChildren<TextMeshProUGUI>(true);
            if (!textComp) return;
            
            textComp.text = text;
            
            var textKeeper = button.GetComponent<TextKeeper>() ?? button.AddComponent<TextKeeper>();
            textKeeper.TextToKeep = text;
        }
    }
    
    public class TextKeeper : MonoBehaviour
    {
        public string TextToKeep = null!;
        
        private TextMeshProUGUI? _textComponent;
        
        private void Start()
        {
            _textComponent = GetComponentInChildren<TextMeshProUGUI>(true);
            if (_textComponent) 
                _textComponent.text = TextToKeep;
        }
        
        private void Update()
        {
            if (_textComponent != null && _textComponent.text != TextToKeep)
                _textComponent.text = TextToKeep;
        }
    }
}