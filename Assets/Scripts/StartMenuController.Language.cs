using UnityEngine;

// The language control on the start screen and in the rooms. It is the picker of the whole game (UI/LanguagePicker.cs):
// starting a game, or creating or joining a room, never takes it away.
public sealed partial class StartMenuController
{
    /// <summary>Where it is, for layout checks.</summary>
    public Rect LanguageRect => LanguagePicker.Rect;
    public Rect LanguagePanel => LanguagePicker.Panel;
    public bool LanguageOpen => LanguagePicker.Open;
}
