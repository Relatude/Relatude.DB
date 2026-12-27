using Microsoft.AspNetCore.Http;
using Relatude.DB.Datamodels;
using Relatude.DB.Nodes;

namespace Relatude.DB.NodeServer.UI;

/// <summary>A part of a picture: from (X, Y), Size of its width and height, all shares of it, made Width pixels wide.</summary>
public sealed record CardPictureTile(double X, double Y, double Size, int Width);
/// <summary>A picture asked for: a node by its internal id and the file property the picture is in, or a part of it.</summary>
public sealed record CardPicture(int Id, Guid P, CardPictureTile? Tile = null);

/// <summary>The pictures of many nodes in one answer, for a chart that draws a node a card (the admin UI's visual pivot, and a CMS's).</summary>
public static class CardPictures {
    /// <summary>
    /// Writes the pictures, at the width of the level, as they come ready: a record each, as cardMedia.ts reads them (see
    /// UIQuery.WriteCardImages). Read in the given context: a node or a file it does not read is answered as no picture.
    /// </summary>
    public static Task WriteAsync(HttpContext http, NodeStore store, QueryContext context, int level, IEnumerable<CardPicture> pictures) =>
        UIQuery.WriteCardImagesOf(http, store, level,
            [.. pictures.Select(p => new UIQuery.CardImageItem(p.Id, p.P, p.Tile is { } t ? new UIQuery.CardTilePayload(t.X, t.Y, t.Size, t.Width) : null))], context, null, tiles: true);
}
