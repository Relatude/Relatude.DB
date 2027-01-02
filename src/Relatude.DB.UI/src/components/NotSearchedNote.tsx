import { Fragment } from "react";
import { openInDatamodel, openInSettings } from "../navigate";
import type { NotSearched } from "../server/query";

/** Why a text search found nothing: the types it passes by, as they have no text index, each a way to where it is turned on. */
export function NotSearchedNote({
  storeId,
  notSearched,
  byName = false,
  onOpen,
}: {
  storeId: string;
  notSearched: NotSearched;
  /** names were looked through as well, so only the text is not searched */
  byName?: boolean;
  onOpen?: () => void;
}) {
  const { types, more, offByDefault } = notSearched;
  const one = types.length + more === 1;
  const go = (open: () => void) => () => {
    open();
    onOpen?.();
  };
  return (
    <div className="not-searched">
      {byName ? "Only the names were searched of " : "Not searched: "}
      {types.map((type, i) => (
        <Fragment key={type.id}>
          {i > 0 && (i === types.length - 1 && more === 0 ? " and " : ", ")}
          <button className="link-button" title="Open the type in the data model, where its text index is" onClick={go(() => openInDatamodel({ typeId: type.id }))}>
            {type.name}
          </button>
        </Fragment>
      ))}
      {more > 0 && ` and ${more} more`}
      {one ? ", as it has no text index. Turn it on for the type" : ", as they have no text index. Turn it on for a type"}
      {offByDefault && (
        <>
          , or for all with{" "}
          <button
            className="link-button"
            title="Open the setting"
            onClick={go(() => openInSettings({ scope: "database", storeId, sectionId: "search", groupId: "indexes", path: "LocalSettings.EnableTextIndexByDefault" }))}
          >
            Index text by default
          </button>
        </>
      )}
      .
    </div>
  );
}
