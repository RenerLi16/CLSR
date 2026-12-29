# Languages

English is in the code, beside the call that shows it: `Loc.T("hud.plan", "Plan: {plan}", plan)`. Simplified Chinese is one
file, `Assets/Resources/CLSRText/zh-Hans.txt`: a key, a tab, the text. The key joins them. Text is only for reading. Rules,
CSV codes, site IDs and the model's input never depend on it.

Check after every change of wording, in either language:

    python3 Tools/Localization/check_catalog.py          # missing keys, lost values, service and game out of step
    python3 Tools/Localization/check_catalog.py --list   # every key with its English

The language can change on any screen of a running game (`UI/LanguagePicker.cs`). So put text into words while drawing it. If it
must be kept, keep what it is about, a `Func<string>`, or all languages at once (`LanguageSettings.InEveryLanguage`), and
compare `Loc.Revision` before reusing anything measured or built, a style with its font included.

Players read **LP** for the resource and **Tutorial Round / 教学回合** for the first round. The check reports older words (EP,
cost, points, practice, 费用, 点数, 练习). Keys, codes, records and requests keep their names.

## Change a text

1. Edit the English in the code and the same key in `zh-Hans.txt`. Keep every `{value}`. `{name}` slots stand for the arguments
   in the order in which they first appear in the English, so a translation may move them.
2. Survey questions and labels are in `Assets/Scripts/Core/Questionnaire.cs`. Their keys are the question and option codes.
   Site, branch and briefing texts stored in map assets have their keys in `Core/AuthoredText.cs`.
3. Support messages exist twice: in the game's catalog (`v2.*` to `v5.*`, `direct.*`, `arg.*`) and in
   `backend/stage5/resources/display_zh_Hans.json`. The game refuses a message that does not match its own copy. New
   games use `v5.*`, and that is what players read. Its English is also in `catalog_v5.json` and `Core/SupportText.cs`: change all
   four together, with a new catalog version once it is out. The earlier ones are frozen for the games that compare them.
4. The bold font holds GB 2312 and the characters now in use. For a rarer character in a heading, build it again (below).

## Add a language

1. **Registry.** An entry in `Languages` (`Assets/Scripts/Core/Localization.cs`): code, its own name, catalog and font paths.
   Set `Unspaced` for a script written without spaces, `Digits` if counts in sentences are digits, `InputMethod` if it is typed
   through an input method. The 文/A picker lists `Languages.All`.
2. **Catalog.** `Assets/Resources/CLSRText/<code>.txt` with every key from `--list`.
3. **Fonts.** A regular and a strong face with their licence in `Assets/Resources/CLSRFonts`. Use the line metrics of Open Sans
   (ascent 1.069, descent 0.293 em), or rows measured for English will clip.
4. **Support messages.** The code in `LOCALES` (`backend/stage5/versions.py`) and `resources/display_<code>.json`, with `_` for
   `-`. The service checks it at start. Add the file to `backend/stage5/deploy/Dockerfile`. Restart the service.
5. `Core/SupportText.cs` accepts a question that ends in `？`. A language with another question mark needs it there.
6. Run the check, the offline tests and the backend tests.

## Fonts

`NotoSansSC-Regular.otf` is the whole Noto Sans SC Regular (30,890 characters), because players type free answers.
`NotoSansSC-Bold.otf` is a subset. Both come from https://github.com/notofonts/noto-cjk, are renamed "Noto Sans SC CLSR" and
have Open Sans's line metrics. Licence: `OFL-NotoSansSC.txt`.
