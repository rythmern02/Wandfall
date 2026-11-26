using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace DeadDrop.Gameplay
{
    sealed class RaidOverlay
    {
        static readonly Color Ink = new Color32(13, 24, 28, 235);
        static readonly Color White = new Color32(231, 237, 229, 255);
        static readonly Color Accent = new Color32(237, 200, 122, 255);
        static readonly Color LobbyInk = new Color32(8, 15, 32, 210);
        static readonly Color LobbySlate = new Color32(17, 28, 48, 245);
        static readonly Color LobbyLine = new Color32(138, 157, 188, 195);

        readonly RectTransform lobby, hud, stick, root;
        RectTransform spectator;
        UnityEngine.UI.Text spectatorLabel, lobbyInfo;
        UnityEngine.UI.InputField codeField;
        UnityEngine.UI.Button joinCode, watchRaid;
        readonly UnityEngine.UI.Text status, spellStatus, wardStatus;
        readonly UnityEngine.UI.Text vitals, bag, interaction, controls;
        readonly UnityEngine.UI.Text feed;
        readonly UnityEngine.UI.Button[] bagSlots = new UnityEngine.UI.Button[Chain.Layout.BagSlots];
        readonly UnityEngine.UI.Text[] bagLabels = new UnityEngine.UI.Text[Chain.Layout.BagSlots];
        readonly UnityEngine.UI.Button useItem, dropItem, recharge;
        readonly UnityEngine.UI.Button interactButton;
        readonly UnityEngine.UI.Image progress;
        readonly GameObject raidReadout;
        readonly RaidMinimap minimap;
        readonly Texture2D terrain;
        readonly UnityEngine.UI.Text route, warning;
        readonly UnityEngine.UI.Image leftDanger, rightDanger;
        readonly UnityEngine.UI.Button play, practice, wardButton;
        readonly UnityEngine.UI.Button[] spells = new UnityEngine.UI.Button[SpellCatalog.SelectableCount];
        readonly UnityEngine.UI.Text[] spellKeys = new UnityEngine.UI.Text[SpellCatalog.SelectableCount];
        readonly Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        readonly Font titleFont = Resources.Load<Font>("Cinzel");

        public RaidOverlay(Transform parent, WarehouseMap map, Action join, Action preview, Action cast, Action ward,
            Action<int> selectSpell, Action interact, Action<int> selectItem, Action use, Action drop, Action reload)
        {
            var canvasObject = new GameObject("Raid overlay", typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler),
                typeof(UnityEngine.UI.GraphicRaycaster));
            canvasObject.transform.SetParent(parent, false);
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = .5f;
            if (EventSystem.current == null)
            {
                var events = new GameObject("Input events", typeof(EventSystem), typeof(InputSystemUIInputModule));
                events.transform.SetParent(parent, false);
                events.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }

            RectTransform canvas = (RectTransform)canvasObject.transform;
            root = canvas;
            var badge = Panel(canvas, "Status strip", new Vector2(0, 1), new Vector2(1, 1),
                new Vector2(24, -24), new Vector2(-24, -74), Ink);
            status = Label(badge, "FREE PLAY  /  DEVNET", 17, Accent, TextAnchor.MiddleLeft);
            status.rectTransform.offsetMin = new Vector2(18, 0);

            lobby = Panel(canvas, "Lobby", new Vector2(0, .5f), new Vector2(0, .5f),
                new Vector2(24, 196), new Vector2(425, -246), LobbyInk);
            var eyebrow = LabelAt(lobby, "VEIL WARDEN", 18, Accent, 22, -22, 350, 28);
            eyebrow.font = titleFont != null ? titleFont : font;
            eyebrow.fontStyle = FontStyle.Bold;
            var heading = LabelAt(lobby, "DEAD DROP", 50, new Color32(235, 241, 255, 255), 20, -49, 375, 76);
            heading.font = eyebrow.font;
            heading.fontStyle = FontStyle.Bold;
            heading.verticalOverflow = VerticalWrapMode.Overflow;
            var headingShadow = heading.gameObject.AddComponent<UnityEngine.UI.Shadow>();
            headingShadow.effectColor = new Color32(26, 46, 96, 210);
            headingShadow.effectDistance = new Vector2(2, -2);
            Panel(lobby, "Gold divider", new Vector2(0, 1), new Vector2(0, 1),
                new Vector2(22, -125), new Vector2(378, -126), new Color32(152, 112, 61, 185));
            play = Button(lobby, "PLAY FREE RAID", 21, -142, 357, 54,
                new Color32(111, 71, 23, 250), new Color32(255, 234, 179, 255), join);
            practice = Button(lobby, "PRACTICE SPELLS", 21, -207, 357, 51, LobbySlate, White, preview);

            hud = Rect(canvas, "Movement HUD", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            leftDanger = Panel(hud, "Left danger edge", Vector2.zero, new Vector2(0, 1),
                new Vector2(0, 0), new Vector2(10, 0), Color.clear).GetComponent<UnityEngine.UI.Image>();
            rightDanger = Panel(hud, "Right danger edge", new Vector2(1, 0), Vector2.one,
                new Vector2(-10, 0), new Vector2(0, 0), Color.clear).GetComponent<UnityEngine.UI.Image>();
            var centre = Vector2.one * .5f;
            Panel(hud, "Reticle horizontal", centre, centre, new Vector2(-7, 1), new Vector2(7, -1), White);
            Panel(hud, "Reticle vertical", centre, centre, new Vector2(-1, 7), new Vector2(1, -7), White);
            stick = Panel(hud, "Stick feedback", new Vector2(0, 0), new Vector2(0, 0),
                new Vector2(85, 124), new Vector2(109, 100), Accent);
            var right = new Vector2(1, 0);
            var spell = Panel(hud, "Spell", right, right, new Vector2(-240, 126), new Vector2(-24, 71), Ink);
            AddButton(spell, cast);
            spellStatus = Label(spell, "TORPORA", 19, Accent, TextAnchor.MiddleCenter);
            spellStatus.fontStyle = FontStyle.Bold;
            var reloadFrame = Panel(hud, "Recharge", right, right, new Vector2(-359, 126), new Vector2(-249, 71), Ink);
            recharge = AddButton(reloadFrame, reload);
            Label(reloadFrame, "RECHARGE", 14, White, TextAnchor.MiddleCenter);
            reloadFrame.gameObject.SetActive(false);
            var wardFrame = Panel(hud, "Custos Lucis", right, right, new Vector2(-240, 191), new Vector2(-24, 136), Ink);
            wardButton = AddButton(wardFrame, ward);
            wardStatus = Label(wardFrame, "CUSTOS LUCIS", 19, White, TextAnchor.MiddleCenter);
            wardStatus.fontStyle = FontStyle.Bold;
            var action = Panel(hud, "Raid interaction", right, right, new Vector2(-296, 191), new Vector2(-24, 136), Ink);
            interactButton = AddButton(action, interact);
            progress = Panel(action, "Channel progress", Vector2.zero, Vector2.zero,
                new Vector2(0, 4), new Vector2(272, 0), Accent).GetComponent<UnityEngine.UI.Image>();
            interaction = Label(action, "", 17, Accent, TextAnchor.MiddleCenter);
            interaction.fontStyle = FontStyle.Bold;
            action.gameObject.SetActive(false);

            var top = new Vector2(0, 1);
            var readout = Rect(hud, "Raid readout", top, new Vector2(1, 1), new Vector2(24, -83), new Vector2(-24, -123));
            raidReadout = readout.gameObject;
            vitals = Label(Panel(readout, "Vitals", top, top, Vector2.zero, new Vector2(256, -40), Ink),
                "", 15, White, TextAnchor.MiddleCenter);
            var topRight = Vector2.one;
            var bagFrame = Panel(readout, "Private bag", topRight, topRight, new Vector2(-384, 0), new Vector2(0, -76), Ink);
            bag = LabelAt(bagFrame, "BAG", 13, Accent, 9, -4, 366, 20);
            for (int i = 0; i < bagSlots.Length; i++)
            {
                int slot = i;
                var item = Panel(bagFrame, $"Bag slot {i + 1}", top, top,
                    new Vector2(8 + i * 62, -29), new Vector2(66 + i * 62, -65), Ink);
                bagSlots[i] = AddButton(item, () => selectItem(slot));
                bagLabels[i] = Label(item, "—", 12, White, TextAnchor.MiddleCenter);
            }
            useItem = Button(bagFrame, "USE", 220, -80, 76, 34, Ink, Accent, use);
            dropItem = Button(bagFrame, "DROP", 300, -80, 76, 34, Ink, Accent, drop);
            SetBagActions(-1, false, false);
            var feedFrame = Rect(readout, "Kill feed", topRight, topRight, new Vector2(-340, -121), new Vector2(0, -199));
            feed = Label(feedFrame, "", 14, White, TextAnchor.UpperRight);
            var mapPanel = Panel(readout, "Raid minimap", top, top, new Vector2(0, -50), new Vector2(190, -268), Ink);
            var mapFrame = Rect(mapPanel, "Map crop", top, top, new Vector2(8, -8), new Vector2(182, -182));
            mapFrame.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
            terrain = map.CreateMinimap();
            var background = Rect(mapFrame, "Walkable terrain", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero)
                .gameObject.AddComponent<UnityEngine.UI.RawImage>();
            background.texture = terrain;
            background.raycastTarget = false;
            minimap = Rect(mapFrame, "Raid markers", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero)
                .gameObject.AddComponent<RaidMinimap>();
            minimap.raycastTarget = false;
            route = LabelAt(mapPanel, "", 13, new Color32(120, 239, 203, 255), 8, -185, 174, 24);
            route.alignment = TextAnchor.MiddleCenter;
            var topCentre = new Vector2(.5f, 1);
            var warningPanel = Panel(readout, "Raid warning", topCentre, topCentre, new Vector2(-182, -54), new Vector2(182, -97), Ink);
            warning = Label(warningPanel, "", 16, White, TextAnchor.MiddleCenter);
            warning.fontStyle = FontStyle.Bold;
            warningPanel.gameObject.SetActive(false);
            raidReadout.SetActive(false);
            var bottom = new Vector2(.5f, 0);
            for (int i = 0; i < spells.Length; i++)
            {
                int index = i;
                float x = -SpellCatalog.SelectableCount * 103 + i * 206;
                var chip = Panel(hud, SpellCatalog.Name((SpellKind)i) + " selector", bottom, bottom,
                    new Vector2(x, 103), new Vector2(x + 196, 57), Ink);
                spells[i] = AddButton(chip, () => selectSpell(index));
                spellKeys[i] = Label(chip, $"{i + 1}  {SpellCatalog.Name((SpellKind)i).ToUpperInvariant()}",
                    15, White, TextAnchor.MiddleCenter);
                spellKeys[i].fontStyle = FontStyle.Bold;
            }
            if (!Application.isMobilePlatform)
            {
                var guide = Rect(hud, "Controls", Vector2.zero, new Vector2(1, 0), new Vector2(24, 46), new Vector2(-24, 18));
                controls = Label(guide, "", 15, White, TextAnchor.MiddleLeft);
            }
            SetPlaying(false);
            SetStick(false, Vector2.zero);
        }

        public void SetStatus(string value)
        {
            if (status.text != value) status.text = value;
        }

        public void SetBusy(bool busy)
        {
            play.interactable = practice.interactable = !busy;
            if (joinCode != null) joinCode.interactable = watchRaid.interactable = codeField.interactable = !busy;
        }

        // ------------------------------------------------------------------ Phase 4: lobbies and spectating

        /// Join code (private lobbies), WATCH RAID (spectate / big screen) and the lobby seat readout.
        public void AddLobbyOptions(Action<string> join, Action<string> watch)
        {
            var upperLeft = new Vector2(0, 1);
            var field = Panel(lobby, "Join code", upperLeft, upperLeft, new Vector2(21, -272), new Vector2(196, -323),
                LobbySlate);
            Frame(field, LobbyLine);
            field.GetComponent<UnityEngine.UI.Image>().raycastTarget = true;
            codeField = field.gameObject.AddComponent<UnityEngine.UI.InputField>();
            var typed = Label(field, "", 22, White, TextAnchor.MiddleCenter);
            typed.supportRichText = false;
            var hint = Label(field, "RAID CODE", 17, new Color(1, 1, 1, .35f), TextAnchor.MiddleCenter);
            codeField.textComponent = typed;
            codeField.placeholder = hint;
            codeField.contentType = UnityEngine.UI.InputField.ContentType.IntegerNumber;
            codeField.characterLimit = 9;
            joinCode = Button(lobby, "JOIN CODE", 204, -272, 174, 51, LobbySlate, White,
                () => join(codeField.text.Trim()));
            watchRaid = Button(lobby, "WATCH RAID", 21, -333, 357, 51, LobbySlate, Accent,
                () => watch(codeField.text.Trim()));
            lobbyInfo = LabelAt(lobby, "", 15, White, 22, -392, 357, 40);
            lobbyInfo.alignment = TextAnchor.UpperLeft;
        }

        public void HideLobby() => lobby.gameObject.SetActive(false);

        public void SetCode(string code)
        {
            if (codeField != null) codeField.text = code;
        }

        public void SetLobbyInfo(string value)
        {
            if (lobbyInfo != null && lobbyInfo.text != value) lobbyInfo.text = value;
        }

        public void BindSpectator(Action previous, Action next, Action overview, Action leave)
        {
            var bottom = new Vector2(.5f, 0);
            spectator = Panel(root, "Spectator", bottom, bottom, new Vector2(-430, 128), new Vector2(430, 24), Ink);
            spectatorLabel = LabelAt(spectator, "", 18, Accent, 16, -8, 828, 36);
            spectatorLabel.alignment = TextAnchor.MiddleCenter;
            spectatorLabel.fontStyle = FontStyle.Bold;
            var dark = new Color32(43, 65, 68, 255);
            Button(spectator, "<  PREV", 16, -50, 190, 44, dark, White, previous);
            Button(spectator, "NEXT  >", 222, -50, 190, 44, dark, White, next);
            Button(spectator, "OVERVIEW", 428, -50, 190, 44, dark, White, overview);
            Button(spectator, "LEAVE", 634, -50, 210, 44, Accent, Ink, leave);
            spectator.gameObject.SetActive(false);
        }

        public void SetSpectator(bool watching, string label = null)
        {
            if (spectator == null) return;
            if (spectator.gameObject.activeSelf != watching) spectator.gameObject.SetActive(watching);
            if (watching)
            {
                lobby.gameObject.SetActive(false);
                hud.gameObject.SetActive(false);
                if (label != null && spectatorLabel.text != label) spectatorLabel.text = label;
            }
        }

        public void SetRaidReadout(bool visible)
        {
            raidReadout.SetActive(visible);
            recharge.gameObject.SetActive(visible && Application.isMobilePlatform);
            if (!visible) SetWarning(null, false, 0);
            if (controls != null)
                controls.text = "WASD MOVE   /   SHIFT SPRINT   /   LMB CAST   /   1–2 SELECT   /   " +
                    (visible ? "E INTERACT   /   B BAG   /   R RECHARGE" : "Q CUSTOS LUCIS");
        }

        public void ShowRoute(WarehouseMap map, byte[] state, in RaidHazards hazard, Vector2Int position, float yaw)
        {
            minimap.Show(map, state, hazard, position, yaw);
            string value = hazard.ExitsOpen ? "EXTRACTION OPEN" : $"EXITS OPEN IN {hazard.SecondsUntil((uint)hazard.ExitsOpenTick)}s";
            if (route.text != value) route.text = value;
        }

        public void SetWarning(string message, bool danger, float edge)
        {
            Color tint = danger ? new Color32(255, 125, 110, 255) : Accent;
            warning.transform.parent.gameObject.SetActive(!string.IsNullOrEmpty(message));
            if (warning.text != message) warning.text = message;
            warning.color = tint;
            leftDanger.color = rightDanger.color = new Color(1f, .16f, .12f, edge);
        }

        public void Release() => UnityEngine.Object.Destroy(terrain);

        public void SetVitals(int health, int armour, int seconds)
        {
            string value = $"HP {health}   /   ARMOUR {armour}   /   {seconds / 60}:{seconds % 60:00}";
            if (vitals.text != value) vitals.text = value;
        }

        public void SetBag(string value)
        {
            if (bag.text != value) bag.text = value;
        }

        public void SetBagItem(int slot, string value)
        {
            if (bagLabels[slot].text != value) bagLabels[slot].text = value;
        }

        public void SetBagActions(int selected, bool canUse, bool canDrop)
        {
            for (int i = 0; i < bagSlots.Length; i++)
                bagSlots[i].targetGraphic.color = i == selected ? new Color32(74, 96, 88, 255) : new Color32(32, 51, 55, 255);
            useItem.gameObject.SetActive(selected >= 0);
            dropItem.gameObject.SetActive(selected >= 0);
            useItem.interactable = canUse;
            dropItem.interactable = canDrop;
        }

        public void SetKillFeed(string value)
        {
            if (feed.text != value) feed.text = value;
        }

        public void SetInteraction(string value, bool canInteract = false, float fraction = 0)
        {
            bool visible = !string.IsNullOrEmpty(value);
            if (interactButton.gameObject.activeSelf != visible) interactButton.gameObject.SetActive(visible);
            if (!visible) return;
            interactButton.interactable = canInteract;
            if (interaction.text != value) interaction.text = value;
            progress.rectTransform.sizeDelta = new Vector2(272 * Mathf.Clamp01(fraction), 4);
        }

        public void SetPlaying(bool playing)
        {
            SetSpectator(false);
            lobby.gameObject.SetActive(!playing);
            hud.gameObject.SetActive(playing);
        }

        public void SetSpell(string name, int charges, bool focusing)
        {
            string value = name + (focusing ? "  /  RECHARGING" : charges >= 0 ? $"  /  {charges}" : "");
            if (spellStatus.text != value) spellStatus.text = value;
        }

        public void SetLoadout(int available, int selected)
        {
            for (int i = 0; i < spells.Length; i++)
            {
                bool canSelect = (available & (1 << i)) != 0;
                spells[i].gameObject.SetActive(canSelect);
                spells[i].GetComponent<UnityEngine.UI.Image>().color = selected == i ? SpellCatalog.Color((SpellKind)i) : Ink;
                spellKeys[i].color = selected == i ? Ink : White;
            }
        }

        public void SetWard(bool available, bool used, double seconds)
        {
            if (wardButton.gameObject.activeSelf != available) wardButton.gameObject.SetActive(available);
            if (!available) return;
            wardButton.interactable = !used;
            string value = seconds > 0 ? $"CUSTOS LUCIS  /  {Math.Ceiling(seconds):0}s" : used ? "CUSTOS LUCIS SPENT" : "CUSTOS LUCIS  /  Q";
            if (wardStatus.text != value) wardStatus.text = value;
        }

        public void SetStick(bool visible, Vector2 direction)
        {
            if (stick.gameObject.activeSelf != visible) stick.gameObject.SetActive(visible);
            if (visible) stick.anchoredPosition = new Vector2(97, 112) + direction * 31;
        }

        UnityEngine.UI.Text LabelAt(RectTransform parent, string value, int size, Color color,
            float x, float y, float w, float h)
        {
            var upperLeft = new Vector2(0, 1);
            var frame = Rect(parent, value, upperLeft, upperLeft, new Vector2(x, y), new Vector2(x + w, y - h));
            return Label(frame, value, size, color, TextAnchor.MiddleLeft);
        }

        UnityEngine.UI.Button Button(RectTransform parent, string title, float x, float y, float w, float h,
            Color background, Color foreground, Action run)
        {
            var upperLeft = new Vector2(0, 1);
            var frame = Panel(parent, title, upperLeft, upperLeft,
                new Vector2(x, y), new Vector2(x + w, y - h), background);
            var button = AddButton(frame, run);
            bool lobbyButton = parent == lobby;
            if (lobbyButton) Frame(frame, title == "PLAY FREE RAID" ? Accent : LobbyLine);
            var label = Label(frame, title, 20, foreground, TextAnchor.MiddleCenter);
            if (lobbyButton && titleFont != null) label.font = titleFont;
            label.fontStyle = FontStyle.Bold;
            return button;
        }

        static void Frame(RectTransform parent, Color color)
        {
            Panel(parent, "Top border", Vector2.up, Vector2.one, new Vector2(0, 0), new Vector2(0, -2), color);
            Panel(parent, "Bottom border", Vector2.zero, Vector2.right, new Vector2(0, 2), Vector2.zero, color);
            Panel(parent, "Left border", Vector2.zero, Vector2.up, Vector2.zero, new Vector2(2, 0), color);
            Panel(parent, "Right border", Vector2.right, Vector2.one, new Vector2(-2, 0), Vector2.zero, color);
        }

        static UnityEngine.UI.Button AddButton(RectTransform frame, Action action)
        {
            var image = frame.GetComponent<UnityEngine.UI.Image>();
            image.raycastTarget = true;
            var button = frame.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => action());
            return button;
        }

        UnityEngine.UI.Text Label(RectTransform parent, string value, int size, Color color, TextAnchor alignment)
        {
            var frame = Rect(parent, "Label", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var label = frame.gameObject.AddComponent<UnityEngine.UI.Text>();
            label.font = font;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.text = value;
            label.raycastTarget = false;
            return label;
        }

        static RectTransform Panel(RectTransform parent, string name, Vector2 min, Vector2 max, Vector2 topLeft,
            Vector2 bottomRight, Color color)
        {
            var frame = Rect(parent, name, min, max, topLeft, bottomRight);
            var image = frame.gameObject.AddComponent<UnityEngine.UI.Image>();
            image.color = color;
            image.raycastTarget = false;
            return frame;
        }

        static RectTransform Rect(RectTransform parent, string name, Vector2 min, Vector2 max,
            Vector2 topLeft, Vector2 bottomRight)
        {
            var frame = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            frame.SetParent(parent, false);
            frame.anchorMin = min;
            frame.anchorMax = max;
            frame.offsetMin = new Vector2(topLeft.x, bottomRight.y);
            frame.offsetMax = new Vector2(bottomRight.x, topLeft.y);
            return frame;
        }
    }
}
