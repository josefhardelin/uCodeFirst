using uCodeFirst.Attributes;

namespace Basicv17.Models.Dictionary;

// Code owns dictionary keys and hierarchy only — never translation values. Sync creates any
// missing key with empty translations and never touches an existing item's translations;
// content editors own the actual translated text via the backoffice. Nested static classes create real parent
// dictionary items in the tree; top-level fields become root items. A C# identifier can't hold
// spaces, so use [DictionaryItem(Alias = "...")] — on a field to override the key that would
// otherwise come from the const's nameof(...) value, or on a static class to override the parent
// item's key that would otherwise come from the class name — when the real Umbraco key needs them.
// Every [DictionaryItem] needs a Guid (UCF001): the item's identity, used as the Umbraco key when
// sync creates it. Change a key's text and sync renames the item with that Guid in place,
// keeping its translations. A parent class without the attribute (Buttons) gets a key derived
// from its path.
public static class DictionaryKeys
{
    public static class Buttons
    {
        [DictionaryItem(Guid = "082d3c44-898d-49b8-966b-8ba6313b0f1a")]
        public const string Submit = nameof(Submit);

        [DictionaryItem(Guid = "cf724429-4505-496d-9d14-bc517c810db0")]
        public const string Cancel = nameof(Cancel);

        [DictionaryItem(Alias = "Button Text", Guid = "b70691b2-5d42-4580-819f-ebd9efb7d120")]
        public const string ButtonText = nameof(ButtonText);
    }

    [DictionaryItem(Alias = "Site Footer", Guid = "f12a9508-07fc-4372-b517-b18060cbc32b")]
    public static class SiteFooter
    {
        [DictionaryItem(Guid = "d0740a81-a456-486a-b0ee-1ada05c74fc2")]
        public const string Copyright = nameof(Copyright);
    }

    [DictionaryItem(Guid = "1388167a-239f-479d-b4d7-7cd1245b8682")]
    public const string SiteTitle = nameof(SiteTitle);
}
