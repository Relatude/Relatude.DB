import { showConfirm } from "./dialogs";

// the files somebody has said may lose their comments, until the page is loaded again
const asked = new Set<string>();

/**
 * Asks before a file with comments is written again without them, as saving a change to the project does:
 * once for each file and visit.
 */
export async function mayRewrite(file: string, hasComments: boolean | undefined): Promise<boolean> {
  if (!hasComments || asked.has(file)) return true;
  const { ok } = await showConfirm(`Save to the project without the comments in ${file}?`, `The whole file is written again, and the comments in it are not kept. Take them from source control afterwards if you need them.`, {
    confirmLabel: "Save to project",
  });
  if (ok) asked.add(file);
  return ok;
}
