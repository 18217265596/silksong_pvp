using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace SilkDuel
{
    // The HUD camera renders these views with the original materials and sorting
    // layers. The original controllers remain attached to A alone.
    internal sealed class MirroredArenaHud
    {
        private const BindingFlags NativeFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly List<HudSprite> masks = new List<HudSprite>();
        private readonly List<HudSprite> silk = new List<HudSprite>();
        private readonly List<ToolSlot> tools = new List<ToolSlot>();
        private readonly Dictionary<ToolCrest, tk2dSpriteAnimationClip> crestArt =
            new Dictionary<ToolCrest, tk2dSpriteAnimationClip>();
        private Camera camera;
        private Transform source, health, rodWidth, toolGroup, toolSpace;
        private GameObject root;
        private HudSprite crest, orb, capLeft, capRight, rod, notch, extender;
        private tk2dBaseSprite chunkArt;
        private tk2dSpriteAnimationClip[] chunkIdle, chunkGlow;
        private tk2dSpriteAnimationClip orbFull, defaultCrest, wandererFull;
        private Transform chunkParent;
        private float firstChunk, chunkDistance;
        private float toolInset;
        private float axis;
        private int drawnMasks, fullMasks, drawnSilk, silkCapacity, healthChildCount;
        private float maskError;

        internal bool Visible { get { return root && root.activeInHierarchy && drawnMasks > 0; } }
        internal bool ShowsSpoolExtender
        {
            get { return Visible && extender.Renderer.enabled && extender.Renderer.gameObject.activeInHierarchy; }
        }
        internal int PaintCount { get; private set; }

        internal void Update(GameCameras cameras, SilkSpool spool, PracticeDummy dummy)
        {
            if (!cameras.hudCamera || !cameras.hudCanvasSlideOut || !spool || !dummy)
            {
                Hide();
                return;
            }

            Transform original = cameras.hudCanvasSlideOut.transform;
            if (!root || source != original || camera != cameras.hudCamera)
            {
                Clear();
                if (!Build(cameras.hudCamera, original, spool)) return;
            }
            if (health.childCount != healthChildCount) RefreshMasks();

            axis = .5f;
            Rect viewport = camera.pixelRect;
            if (!camera.targetTexture && viewport.width > 0f)
            {
                Rect safe = Screen.safeArea;
                float left = Mathf.Max(safe.xMin, viewport.xMin);
                float right = Mathf.Min(safe.xMax, viewport.xMax);
                if (right > left) axis = ((left + right) * .5f - viewport.xMin) / viewport.width;
            }

            drawnMasks = fullMasks = 0;
            maskError = 0;
            for (int i = 0; i < masks.Count; i++)
            {
                HudSprite mask = masks[i];
                bool present = i < dummy.MaxHealth;
                bool full = i < dummy.Hp;
                mask.Place(this, mask.Source.transform.position, false);
                mask.Display(present, full ? null : mask.Special);
                if (!present || !mask.Renderer.enabled) continue;
                drawnMasks++;
                if (full) fullMasks++;
                float sum = camera.WorldToViewportPoint(mask.Source.transform.position).x +
                    camera.WorldToViewportPoint(mask.Renderer.transform.position).x;
                maskError = Mathf.Max(maskError, Mathf.Abs(sum - 2f * axis) * viewport.width);
            }

            tk2dSpriteAnimationClip frame;
            if (!dummy.HudCrest || !crestArt.TryGetValue(dummy.HudCrest, out frame)) frame = defaultCrest;
            if (dummy.HudCrest == GlobalSettings.Gameplay.WandererCrest && dummy.Silk >= 9)
                frame = wandererFull;
            // The native crest frame extends from the outer orb toward the masks.
            crest.Place(this, crest.Source.transform.position, true);
            crest.Display(true, frame, true);
            orb.Place(this, orb.Source.transform.position, true);
            orb.Display(dummy.Silk >= 9, orbFull, true);
            Vector3 toolOrigin = UpdateSilk(dummy.Silk, dummy.MaxSilk, dummy.HudBasicSilk);

            int slotIndex = 0;
            foreach (ToolSlot slot in tools)
            {
                DuelHud.ToolReadout readout = new DuelHud.ToolReadout();
                if (dummy.Tools != null)
                {
                    foreach (DuelHud.ToolReadout tool in dummy.Tools)
                        if (tool.Binding == slot.Binding) { readout = tool; break; }
                }
                slot.Update(this, readout, slotIndex, dummy.Silk, toolOrigin);
                if (readout.Icon) slotIndex++;
            }

            root.SetActive(drawnMasks == dummy.MaxHealth);
            if (Visible) PaintCount++;
        }

        private bool Build(Camera hudCamera, Transform native, SilkSpool spool)
        {
            health = native.Find("Health");
            toolGroup = native.Find("Tool Icons");
            Transform crestSource = spool.transform.Find("Bind Orb");
            Transform orbSource = spool.transform.Find("Bind Orb/Orb");
            Transform left = spool.transform.Find("Thread Spool/Parent/Active/Cap L");
            Transform right = Read<Transform>(typeof(SilkSpool), spool, "capR");
            rodWidth = Read<Transform>(typeof(SilkSpool), spool, "seg1");
            Transform segment = spool.transform.Find("Thread Spool/Parent/Active/Seg1 Parent/Seg1");
            Transform extension = spool.transform.Find("Thread Spool/Parent/Extender Tool/Extender Sprite");
            GameObject bindNotch = Read<GameObject>(typeof(SilkSpool), spool, "bindNotch");
            GameObject chunk = Read<GameObject>(typeof(SilkSpool), spool, "silkChunkPrefab");
            if (!health || !toolGroup || !crestSource || !orbSource || !left || !right ||
                !segment || !extension || !bindNotch || !chunk) return false;

            camera = hudCamera;
            source = native;
            root = new GameObject("SilkDuel HUD B");
            root.transform.SetParent(camera.transform, false);
            root.SetActive(false);
            RefreshMasks();

            crest = NewHudSprite(crestSource);
            orb = NewHudSprite(orbSource);
            ReadCrestArt(crestSource);
            orbFull = orbSource.GetComponent<tk2dSpriteAnimator>().GetClipByName("Bind Orb Up");
            capLeft = NewHudSprite(left);
            capRight = NewHudSprite(right);
            capRight.Special = right.GetComponent<tk2dSpriteAnimator>().GetClipByName("Cap Idle");
            rod = NewHudSprite(segment);
            notch = NewHudSprite(bindNotch.transform);
            extender = NewHudSprite(extension);
            extender.Special = extension.GetComponent<tk2dSpriteAnimator>().GetClipByName("Spool Extender Appear");
            var positioner = toolGroup.GetComponent<PositionRelativeTo>();
            toolSpace = Read<Transform>(typeof(PositionRelativeTo), positioner, "inSpace");
            toolInset = positioner.Offset.x;
            chunkParent = Read<Transform>(typeof(SilkSpool), spool, "chunkParent");
            firstChunk = Read<float>(typeof(SilkSpool), spool, "firstChunk_x");
            chunkDistance = Read<float>(typeof(SilkSpool), spool, "chunkDistance_x");
            chunkArt = chunk.GetComponent<tk2dBaseSprite>();
            tk2dSpriteAnimator chunkAnimator = chunk.GetComponent<tk2dSpriteAnimator>();
            chunkIdle = new tk2dSpriteAnimationClip[3];
            chunkGlow = new tk2dSpriteAnimationClip[3];
            for (int i = 0; i < chunkIdle.Length; i++)
            {
                chunkIdle[i] = chunkAnimator.GetClipByName("SilkChunk Idle " + (i + 1));
                chunkGlow[i] = chunkAnimator.GetClipByName("SilkChunk Glow " + (i + 1));
            }

            foreach (string name in new[] { "Tool Icon U", "Tool Icon N", "Tool Icon D" })
                tools.Add(new ToolSlot(root.transform, toolGroup.Find(name).GetComponent<ToolHudIcon>()));
            return true;
        }

        private void RefreshMasks()
        {
            healthChildCount = health.childCount;
            foreach (HudSprite old in masks)
            {
                old.Renderer.enabled = false;
                Object.Destroy(old.Renderer.gameObject);
            }
            masks.Clear();
            var candidates = new List<Transform>();
            foreach (Transform child in health)
                if (child.name == "Health 1" || child.name == "Health 2+(Clone)") candidates.Add(child);
            candidates.Sort((a, b) => a.localPosition.x.CompareTo(b.localPosition.x));
            foreach (Transform candidate in candidates)
            {
                var animation = candidate.GetComponent<tk2dSpriteAnimator>();
                var mask = NewHudSprite(candidate.Find("Idle"));
                mask.Special = animation.GetClipByName("Health Empty");
                masks.Add(mask);
            }
        }

        private void ReadCrestArt(Transform crestSource)
        {
            var animator = crestSource.GetComponent<tk2dSpriteAnimator>();
            defaultCrest = animator.GetClipByName("HUD Frame Idle");
            wandererFull = animator.GetClipByName("HUD Frame Wanderer Full");
            crestArt.Clear();
            crestArt.Add(GlobalSettings.Gameplay.HunterCrest, defaultCrest);
            crestArt.Add(GlobalSettings.Gameplay.HunterCrest2, animator.GetClipByName("HUD Frame Hunter v2 Idle"));
            crestArt.Add(GlobalSettings.Gameplay.HunterCrest3, animator.GetClipByName("HUD Frame Hunter v3 Idle"));
            crestArt.Add(GlobalSettings.Gameplay.CloaklessCrest, animator.GetClipByName("HUD Frame Cloakless Idle"));
            crestArt.Add(GlobalSettings.Gameplay.WarriorCrest, animator.GetClipByName("HUD Frame Warrior Idle"));
            crestArt.Add(GlobalSettings.Gameplay.ReaperCrest, animator.GetClipByName("HUD Frame Reaper Idle"));
            crestArt.Add(GlobalSettings.Gameplay.WandererCrest, animator.GetClipByName("HUD Frame Wanderer Idle"));
            crestArt.Add(GlobalSettings.Gameplay.CursedCrest, animator.GetClipByName("HUD Frame Witch Idle"));
            crestArt.Add(GlobalSettings.Gameplay.WitchCrest, animator.GetClipByName("HUD Frame FWitch Idle"));
            crestArt.Add(GlobalSettings.Gameplay.ToolmasterCrest, animator.GetClipByName("HUD Frame Toolmaster Idle"));
            crestArt.Add(GlobalSettings.Gameplay.SpellCrest, animator.GetClipByName("HUD Frame Spell Idle"));
        }

        private Vector3 UpdateSilk(int amount, int capacity, int basicCapacity)
        {
            int shown = Mathf.Clamp(amount, 0, capacity);
            bool extended = capacity > basicCapacity;
            float end = firstChunk + chunkDistance * (Mathf.Max(basicCapacity, 9) - 1) + .15f;
            var capTransform = capRight.Source.transform;
            Vector3 capPosition = capTransform.localPosition;
            capPosition.x = end;
            Vector3 capWorld = capTransform.parent.TransformPoint(capPosition);
            capRight.Place(this, capWorld, true);
            capRight.Display(!extended, capRight.Special);
            capLeft.Follow(this, true, true);
            rod.Follow(this, true, true);
            Vector3 rodScale = rod.Renderer.transform.localScale;
            rodScale.x = -rodWidth.parent.lossyScale.x * rod.Source.transform.localScale.x * end;
            rod.Renderer.transform.localScale = rodScale;
            notch.Follow(this, basicCapacity > 9, true);
            extender.Place(this, extender.Source.transform.position + capWorld - capTransform.position, true);
            extender.Display(extended, extender.Special, true);

            while (silk.Count < shown) silk.Add(new HudSprite(root.transform, chunkArt));
            drawnSilk = 0;
            silkCapacity = capacity;
            for (int i = 0; i < silk.Count; i++)
            {
                HudSprite chunk = silk[i];
                Vector3 point = chunkParent.TransformPoint(
                    new Vector3(firstChunk + i * chunkDistance, 0f, -.002f - i * .00001f));
                chunk.Place(this, point, true);
                chunk.Renderer.transform.localScale = chunkParent.lossyScale;
                var clip = shown >= 9 && i < 9 ? chunkGlow[i % 3] : chunkIdle[i % 3];
                chunk.Display(i < shown, clip);
                if (chunk.Renderer.enabled) drawnSilk++;
            }

            // A's layout can include offsets for its other equipped items. Start at B's own spool.
            Vector3 toolOrigin = toolSpace.InverseTransformPoint(toolGroup.position);
            toolOrigin.x = toolSpace.InverseTransformPoint(capWorld).x + toolInset + (extended ? .45f : 0f);
            return toolSpace.TransformPoint(toolOrigin);
        }

        private HudSprite NewHudSprite(Transform target)
        {
            return new HudSprite(root.transform, target.GetComponent<tk2dBaseSprite>());
        }

        private Vector3 Reflect(Vector3 point)
        {
            Vector3 viewport = camera.WorldToViewportPoint(point);
            viewport.x = 2f * axis - viewport.x;
            return camera.ViewportToWorldPoint(viewport);
        }

        internal void Hide()
        {
            if (root) root.SetActive(false);
        }

        internal void Clear()
        {
            Hide();
            if (root) Object.Destroy(root);
            root = null;
            source = null;
            camera = null;
            masks.Clear();
            silk.Clear();
            foreach (ToolSlot tool in tools) tool.Clear();
            tools.Clear();
        }

        internal string GetAudit()
        {
            var result = new StringBuilder();
            result.AppendFormat("B render visible={0}; masks={1}/{2}; silk={3}/{4}; mirror error={5:F2}px",
                Visible, fullMasks, drawnMasks, drawnSilk, silkCapacity, maskError);
            if (ShowsSpoolExtender) result.Append("; spool extender");
            foreach (ToolSlot tool in tools)
            {
                if (tool.Visible)
                    result.AppendFormat("; {0}:{1}={2}/{3} fill={4:F3}", tool.Binding, tool.Art,
                        tool.Amount, tool.Capacity, tool.Fill);
            }
            return result.ToString();
        }

        private static T Read<T>(System.Type owner, object instance, string name)
        {
            return (T)owner.GetField(name, NativeFields).GetValue(instance);
        }

        private sealed class HudSprite
        {
            private readonly tk2dSprite sprite;
            internal readonly tk2dBaseSprite Source;
            internal readonly Renderer SourceRenderer;
            internal readonly Renderer Renderer;
            internal tk2dSpriteAnimationClip Special;

            internal HudSprite(Transform parent, tk2dBaseSprite original)
            {
                Source = original;
                SourceRenderer = original.GetComponent<Renderer>();
                var view = new GameObject(original.name);
                view.layer = original.gameObject.layer;
                view.transform.SetParent(parent, false);
                sprite = view.AddComponent<tk2dSprite>();
                Renderer = sprite.GetComponent<Renderer>();
                Renderer.sortingLayerID = SourceRenderer.sortingLayerID;
                sprite.SortingOrder = SourceRenderer.sortingOrder;
            }

            internal void Place(MirroredArenaHud hud, Vector3 position, bool reverseShape)
            {
                Transform target = Renderer.transform;
                Transform original = Source.transform;
                target.SetPositionAndRotation(hud.Reflect(position), original.rotation);
                Vector3 scale = original.lossyScale;
                if (reverseShape) scale.x = -scale.x;
                target.localScale = scale;
            }

            internal void Follow(MirroredArenaHud hud, bool visible, bool reverseShape)
            {
                Place(hud, Source.transform.position, reverseShape);
                Display(visible, null);
            }

            internal void Display(bool visible, tk2dSpriteAnimationClip clip, bool lastFrame = false)
            {
                Renderer.enabled = visible;
                if (!visible) return;
                var frame = clip != null && clip.frames.Length > 0 ? clip.frames[lastFrame ? clip.frames.Length - 1 : 0] : null;
                var collection = frame == null ? Source.Collection : frame.spriteCollection;
                int spriteId = frame == null ? Source.spriteId : frame.spriteId;
                if (sprite.Collection != collection || sprite.spriteId != spriteId) sprite.SetSprite(collection, spriteId);
                sprite.scale = Source.scale;
                sprite.color = Color.white;
            }
        }

        private sealed class ToolSlot
        {
            private readonly Transform layout;
            private readonly SpriteRenderer icon;
            private readonly Material iconMaterial;
            private readonly Canvas canvas;
            private readonly Image fill, background;
            private readonly Transform view;
            private readonly Vector3 canvasOffset, canvasScale;
            private readonly Quaternion canvasRotation;
            private readonly Color activeColor, inactiveColor;
            internal readonly AttackToolBinding Binding;
            internal bool Visible { get { return view.gameObject.activeInHierarchy && icon.sprite; } }
            internal string Art { get { return icon.sprite.name; } }
            internal int Amount { get; private set; }
            internal int Capacity { get; private set; }
            internal float Fill { get { return fill.fillAmount; } }

            internal ToolSlot(Transform parent, ToolHudIcon source)
            {
                layout = source.transform.parent.parent;
                Binding = Read<AttackToolBinding>(typeof(ToolHudIcon), source, "binding");
                activeColor = Read<Color>(typeof(RadialHudIcon), source, "activeColor");
                inactiveColor = Read<Color>(typeof(RadialHudIcon), source, "inactiveColor");
                SpriteRenderer nativeIcon = Read<SpriteRenderer>(typeof(RadialHudIcon), source, "icon");
                Image nativeFill = Read<Image>(typeof(RadialHudIcon), source, "radialImage");
                Canvas nativeCanvas = nativeFill.GetComponentInParent<Canvas>(true);
                canvasOffset = nativeCanvas.transform.localPosition;
                canvasScale = nativeCanvas.transform.localScale;
                canvasRotation = nativeCanvas.transform.localRotation;

                view = new GameObject(source.name).transform;
                view.SetParent(parent, false);
                icon = new GameObject(nativeIcon.name).AddComponent<SpriteRenderer>();
                icon.transform.SetParent(view, false);
                icon.gameObject.layer = nativeIcon.gameObject.layer;
                iconMaterial = new Material(nativeIcon.sharedMaterial);
                iconMaterial.DisableKeyword("RECOLOUR");
                iconMaterial.DisableKeyword("CAN_HUESHIFT");
                icon.sharedMaterial = iconMaterial;
                icon.sortingLayerID = nativeIcon.sortingLayerID;
                icon.sortingOrder = nativeIcon.sortingOrder;
                icon.flipX = nativeIcon.flipX;
                icon.flipY = nativeIcon.flipY;

                // This subtree contains the original world-space Canvas and its UI layout components only.
                canvas = Object.Instantiate(nativeCanvas, view, false);
                background = canvas.transform.Find("Background Image").GetComponent<Image>();
                fill = background.transform.Find("Radial Image").GetComponent<Image>();
                background.raycastTarget = fill.raycastTarget = false;
            }

            internal void Clear() { Object.Destroy(iconMaterial); }

            internal void Update(MirroredArenaHud hud, DuelHud.ToolReadout tool, int index, int silk, Vector3 toolOrigin)
            {
                view.gameObject.SetActive(tool.Icon);
                if (!tool.Icon) return;
                bool empty = tool.SilkCost > 0 ? silk < tool.SilkCost :
                    tool.MaxAmmo > 0 && !tool.Unlimited && tool.Ammo <= 0 && !tool.UsableWhenEmpty;
                bool useReadyIcon = !empty && tool.ReadyIcon;
                Vector3 point = new Vector3(index * 1.2f, 0f, 0f);
                Vector3 position = toolOrigin + layout.TransformVector(point);
                icon.transform.SetPositionAndRotation(hud.Reflect(position), layout.rotation);
                float iconScale = useReadyIcon ? 1.4f : tool.IconScale;
                icon.transform.localScale = Vector3.Scale(layout.lossyScale, new Vector3(iconScale, iconScale, 1f));
                icon.sprite = useReadyIcon ? tool.ReadyIcon : tool.Icon;
                icon.color = empty ? inactiveColor : activeColor;

                canvas.transform.SetPositionAndRotation(hud.Reflect(position + layout.TransformVector(canvasOffset)),
                    layout.rotation * canvasRotation);
                canvas.transform.localScale = Vector3.Scale(layout.lossyScale, canvasScale);
                Amount = tool.Ammo;
                Capacity = tool.MaxAmmo;
                fill.fillAmount = tool.MaxAmmo > 0 && !tool.Unlimited ?
                    Mathf.Clamp01((float)tool.Ammo / tool.MaxAmmo) : 1f;
                background.fillAmount = 1f - fill.fillAmount;
                fill.color = empty && tool.MaxAmmo == 0 ? tool.ToolColor * inactiveColor : tool.ToolColor;
            }

        }
    }
}
