using GlobalEnums;
using UnityEngine;

namespace SilkDuel
{
    internal sealed class NativeArenaHud
    {
        private readonly MirroredArenaHud mirror = new MirroredArenaHud();
        private GameCameras ownedCameras;
        private PlayerData ownedPlayer;
        private SilkSpool lastSpool;
        private bool originalHealthFlag, temporarilyUnhidden;
        private int lastHealthMax = -1;
        private int lastSilkMax = -1;
        private float nextShow;
        private float nextReveal;

        internal bool Visible
        {
            get
            {
                return ownedCameras && ownedCameras.IsHudVisible && !HudGlobalHide.IsHidden &&
                    ownedPlayer != null && ownedPlayer.showHealthUI;
            }
        }

        internal bool MirrorVisible { get { return mirror.Visible; } }
        internal bool MirrorShowsSpoolExtender { get { return mirror.ShowsSpoolExtender; } }
        internal int MirrorPaintCount { get { return mirror.PaintCount; } }
        internal string GetMirrorAudit() { return mirror.GetAudit(); }

        internal void Apply(bool active, PracticeDummy dummy, bool hideMirror = false)
        {
            if (!active || !DuelSaveScope.Enabled)
            {
                Restore();
                return;
            }

            GameManager game = GameManager.SilentInstance;
            GameCameras cameras = GameCameras.SilentInstance;
            if (!game || !cameras || game.IsInSceneTransition || cameras.IsInCinematic ||
                game.GameState != GameState.PLAYING || !PlayerData.HasInstance)
            {
                mirror.Hide();
                return;
            }

            PlayerData data = PlayerData.instance;
            if (data.isInventoryOpen)
            {
                mirror.Hide();
                return;
            }
            bool first = cameras != ownedCameras || !ReferenceEquals(data, ownedPlayer);
            if (first)
            {
                Restore();
                ownedCameras = cameras;
                ownedPlayer = data;
                originalHealthFlag = data.showHealthUI;
                temporarilyUnhidden = HudGlobalHide.IsHidden;
                if (temporarilyUnhidden) HudGlobalHide.IsHidden = false;
            }

            bool healthFlagChanged = !data.showHealthUI;
            if (healthFlagChanged) data.showHealthUI = true;

            if (first || (!cameras.IsHudVisible && Time.unscaledTime >= nextShow))
            {
                cameras.HUDIn();
                nextShow = Time.unscaledTime + .75f;
            }

            SilkSpool spool = cameras.silkSpool;
            if (!spool) spool = SilkSpool.Instance;
            int healthMax = data.CurrentMaxHealth;
            int silkMax = data.CurrentSilkMax;
            if (first || healthFlagChanged || healthMax != lastHealthMax)
            {
                EventRegister.SendEvent(EventRegisterEvents.HeroHealed, null);
                EventRegister.SendEvent(EventRegisterEvents.HealthUpdate, null);
                nextReveal = 0f;
            }
            if (spool && (first || spool != lastSpool || silkMax != lastSilkMax))
                spool.DrawSpool();
            if (first || spool != lastSpool) ToolItemManager.ReportAllBoundAttackToolsUpdated();

            if (Time.unscaledTime >= nextReveal)
            {
                RevealTutorialHud(cameras);
                nextReveal = Time.unscaledTime + .15f;
            }

            lastHealthMax = healthMax;
            lastSilkMax = silkMax;
            lastSpool = spool;
            if (hideMirror || !Visible || game.IsGamePaused()) mirror.Hide();
            else mirror.Update(cameras, spool, dummy);
        }

        private static void RevealTutorialHud(GameCameras cameras)
        {
            // The original introduction normally releases these two waiting states.
            if (!cameras.hudCanvasSlideOut) return;
            Transform root = cameras.hudCanvasSlideOut.transform;
            Transform health = root.Find("Health");
            if (health)
            {
                foreach (Transform member in health)
                {
                    var mask = member.GetComponent<PlayMakerFSM>();
                    if (mask && mask.FsmName == "health_display" && mask.ActiveStateName == "First Pause")
                        mask.SendEvent("SHOW HP");
                }
            }
            Transform bindOrb = root.Find("Thread/Spool/Bind Orb");
            if (bindOrb)
            {
                foreach (var display in bindOrb.GetComponents<PlayMakerFSM>())
                    if (display.FsmName == "Display" && display.ActiveStateName == "First Pause")
                        display.SendEvent("SHOW HP");
            }
            Transform spool = root.Find("Thread/Spool");
            Transform tools = root.Find("Tool Icons");
            bool needsIntroEvent = AwakenIntroWait(spool, "Animate") | AwakenIntroWait(tools, "Icons Scale In");
            if (needsIntroEvent)
                EventRegister.SendEvent("SPOOL APPEAR", null);
        }

        private static bool AwakenIntroWait(Transform target, string fsmName)
        {
            if (!target) return false;
            foreach (var fsm in target.GetComponents<PlayMakerFSM>())
            {
                if (fsm.FsmName != fsmName || fsm.ActiveStateName != "Wait for Intro") continue;
                fsm.enabled = true;
                fsm.SendEvent("SPOOL APPEAR");
                return true;
            }
            return false;
        }

        internal void Restore()
        {
            mirror.Clear();
            if (ownedPlayer == null) return;
            ownedPlayer.showHealthUI = originalHealthFlag;
            if (temporarilyUnhidden && !HudGlobalHide.IsHidden) HudGlobalHide.IsHidden = true;
            temporarilyUnhidden = false;
            ownedCameras = null;
            ownedPlayer = null;
            lastSpool = null;
            lastHealthMax = lastSilkMax = -1;
            nextShow = 0f;
            nextReveal = 0f;
        }

    }
}
