using Relatude.DB.Common;
using Relatude.DB.Nodes;
using Relatude.DB.Web.Models;
using __NAMESPACE__.Relatude.Models;

namespace __NAMESPACE__.Data;

/// <summary>The content a new database starts with: the home page, and a page below it.</summary>
public static class Seed {
    /// <summary>The home page's id, which the URL manager answers "/" with (Program.cs).</summary>
    public static readonly Guid HomeId = new("8c0f6f1e-3b0a-4c47-9d8e-2f5a1c000001");

    public static void IfEmpty(NodeStore db) {
        if (db.Query<IHomePage>().Count() > 0) return;
        var home = db.CreateAndInsert<IHomePage>(h => {
            h.Name = "__NAME__";
            h.Headline = "Welcome to __NAME__";
            h.Intro = "A website on Relatude.DB. Its pages are nodes in a tree, and each page's type picks the view it renders with.";
            h.ShowInMenu = false;
        }, new NodeKey(HomeId));
        db.UpdateAddress(home.Id, "home");

        var about = db.CreateAndInsert<ITextPage>(p => {
            p.Name = "About";
            p.Intro = "What this site is about.";
            p.Body = "<p>Edit this page in the admin UI, at /relatude.db, or add pages of your own below the home page.</p>";
        });
        // the relation first: the URL manager checks an address against the page's siblings
        db.AddRelation<IPage>(home.Id, p => p.Children, about.Id);
        db.UpdateAddress(about.Id, "about");
    }
}
