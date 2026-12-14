namespace uCodeFirst;

/// <summary>Constants for common property group/tab names, à la Episerver SystemTabNames.</summary>
public static class Groups
{
    public const string Content = "Content";
    public const string Settings = "Settings";
    public const string SEO = "SEO";
    public const string Navigation = "Navigation";
    public const string Media = "Media";

    /// <summary>
    /// No tab or group: <c>[Group(Groups.None)]</c> puts the property directly on the content type, outside any
    /// container (Umbraco shows these above the tabs). A property without <c>[Group]</c> goes in
    /// <see cref="Content"/> instead.
    /// </summary>
    public const string None = "";
}
