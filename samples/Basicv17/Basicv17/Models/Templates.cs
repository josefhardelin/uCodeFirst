using uCodeFirst.Attributes;

namespace Basicv17.Models;

// Demonstrates Umbraco's master/parent template hierarchy. Each field's own literal value IS the
// template's alias — matched verbatim against [DocumentType(DefaultTemplate: ...)] — so there's no
// separate Alias to keep in sync. Each Guid is the template's Umbraco key (the same key uSync
// exports for it). Layout has no Master and becomes a top-level template; StartPage declares Layout
// as its Master, so code-first creates it with `Layout = "_layout.cshtml";` wired into its content,
// matching StartPage's DefaultTemplate: Templates.StartPage (see Pages/StartPage.cs). Once a
// template exists, sync never edits its view — changing Master later only logs a warning, and the
// view's Layout line is updated by hand.
public static class Templates
{
    [Template(Guid = "d2c45aae-cdab-41a8-8e71-7a02ed617f7e")]
    public const string Layout = "_Layout";

    [Template(Master = Layout, Guid = "4201a7d9-e800-4edf-a808-62ae96598e75")]
    public const string StartPage = "startPage";

    [Template(Guid = "41db848e-1507-4987-8e2e-75cb948a4046")]
    public const string NewsArticle = "newsArticle";
}
