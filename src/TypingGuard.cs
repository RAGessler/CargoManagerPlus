using System.Collections.Generic;
using NuclearOption.MissionEditorScripts;
using Rewired;
using UnityEngine;

// Keeps the game's keys quiet while the search box is being typed in, so "t" types a t
// instead of opening the chat. The game only watches for focused text boxes in the mission
// editor, so here it is told, and the keyboard bindings are switched off as the chat does.
internal class TypingGuard
{
    private readonly HashSet<ControllerMap> off = new HashSet<ControllerMap>();
    private bool held;
    private float typedAt;

    // Called every frame. The keys come back a moment after typing stops, so the Enter or
    // Esc that leaves the box does nothing else.
    internal void Update(bool typing)
    {
        if (typing)
        {
            held = true;
            typedAt = Time.unscaledTime;
            InputFieldChecker.InsideInputField = true;
            GameplayUI.AllowPauseKeybind = false;
            // Every frame: a chat closed just before would otherwise switch them back on.
            Player player = GameManager.playerInput;
            if (player == null) return;
            foreach (ControllerMap map in player.controllers.maps.GetAllMaps(ControllerType.Keyboard))
            {
                if (!map.enabled) continue;
                off.Add(map);
                map.enabled = false;
            }
        }
        else if (held && Time.unscaledTime - typedAt > 0.1f
            && !Input.GetKey(KeyCode.Return) && !Input.GetKey(KeyCode.KeypadEnter) && !Input.GetKey(KeyCode.Escape))
        {
            Release();
        }
    }

    internal void Release()
    {
        if (!held) return;
        held = false;
        InputFieldChecker.InsideInputField = false;
        // An open chat keeps the keys off, and gives them all back itself when it closes.
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        ChatBox chat = ui != null && ui.chatCanvas != null ? ui.chatCanvas.GetComponentInChildren<ChatBox>(true) : null;
        if (chat == null || !chat.isActiveAndEnabled)
        {
            foreach (ControllerMap map in off) map.enabled = true;
            GameplayUI.AllowPauseKeybind = true;
        }
        off.Clear();
    }
}
