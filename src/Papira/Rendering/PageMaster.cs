namespace Papira.Rendering;

/// <summary>
/// Decides, one page at a time, what the pages of a run look like. A run described in code keeps the size
/// and the margins it was given; a document written as markup says it with <c>@page</c> rules, which may
/// give the first page, the left and right pages and the pages of a named part of the document each a
/// size and margins of their own, and may ask for a page to be left blank so that a chapter starts on a
/// right-hand page. What a page is depends on what ended the page before it, so it is asked for just
/// before the page is laid out.
/// </summary>
internal abstract class PageMaster
{
    /// <summary>
    /// The page about to be laid out, whose number <see cref="LayoutContext.PageNumber"/> already holds.
    /// A blank page is one put in before the content carries on: nothing of the content is laid out on
    /// it, and the next call is for the same content again.
    /// </summary>
    public abstract PageFrame Begin(LayoutContext context);

    /// <summary>Forgets every page, before the run is laid out again from its start.</summary>
    public abstract void Reset();
}

/// <summary>The size of one page, the margins its content is laid out inside, and whether it is to stay blank.</summary>
internal readonly record struct PageFrame(PageSize Size, float Left, float Top, float Right, float Bottom, bool Blank);
