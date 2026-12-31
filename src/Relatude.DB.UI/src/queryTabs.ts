import type { FacetSelection, PivotAxisOptions, PivotLevelSpec, PivotMeasureSpec, SearchMatch, PropertyScope } from "./server/query";

/**
 * The queries open on the query page, one tab each, kept per database in localStorage.
 *
 * A query is everything that decides what the page asks the server for - the type, the text, the
 * knobs, the facet selection, the kind of query and how its result is shown - and nothing about
 * where someone is in the answer: the page number, the open node and the widths are the session's,
 * not the query's. What is stored is the query as the page has it, so coming back finds every tab
 * exactly as it was left, still running against whatever the database holds now.
 */

/** search: the hits, as a list or a table of chosen columns; groups and pivot: summaries of them; visual: every hit as a card; map: every hit where it is; cloud: the words they are written with. */
export type QueryMode = "search" | "groups" | "pivot" | "visual" | "map" | "cloud";
export type HitsView = "list" | "table";
/** How a summary is shown: the numbers, or bars drawn from them. */
export type SummaryView = "table" | "chart";

export interface PivotDefinition {
  rows: PivotLevelSpec[];
  columns: PivotLevelSpec[];
  measures: PivotMeasureSpec[];
  rowOptions: PivotAxisOptions;
  columnOptions: PivotAxisOptions;
  subTotals: boolean;
  view: SummaryView;
  /** The measure the chart draws, by name; null is the first one. */
  chartMeasure: string | null;
}

export interface GroupByDefinition {
  keys: PivotLevelSpec[];
  measures: PivotMeasureSpec[];
  includeMissing: boolean;
  sort: { by: string; descending: boolean } | null;
  view: SummaryView;
  /** The measure the chart draws, by name; null is the count. */
  chartMeasure: string | null;
}

/** The visual pivot: what colours the cards and what stacks them. A mode is auto | values | ranges. */
export interface VisualDefinition {
  /** the property whose values colour the cards; null is one colour for all of them */
  colorProperty: string | null;
  colorMode: string;
  /** the property whose values give the cards their shapes; null (and absent, in an older save) is the plain card */
  shapeProperty?: string | null;
  shapeMode?: string;
  /**
   * The property whose values give the cards their thickness. Choosing one is what turns the
   * picture into a picture of solids, seen through a camera that orbits; null (and absent, in an
   * older save) is the flat picture.
   */
  depthProperty?: string | null;
  depthMode?: string;
  /**
   * The property whose values lay the cards in rows one behind another along the depth axis - a
   * second axis for the bars, the way bars are the first. Choosing one also turns the picture into a
   * picture of solids; null (and absent) keeps it in a single plane.
   */
  depthGroupProperty?: string | null;
  depthGroupMode?: string;
  /**
   * How far the picture of solids is stretched along each axis, 1 being the shape the layout chooses
   * for itself: `xScale` how far it reaches across, `depthScale` how far it reaches back. Absent is 1.
   */
  xScale?: number;
  depthScale?: number;
  /** the property whose values the cards are stacked into bars by; null is the grid */
  barProperty: string | null;
  barMode: string;
  /** the property the cards are laid in the order of - along the grid, up each bar; null is the result's order */
  sortProperty?: string | null;
  sortDescending?: boolean;
  /** the legend beside the picture */
  legend: boolean;
  /** whether the two folded-away channels - thickness and shape - are on show; absent is folded */
  extras?: boolean;
  /**
   * Whether a card close enough to show one is given its picture - the photograph, or the placeholder
   * with the node's name on it - or stays a plain block of its colour. Kept twice, once for each kind
   * of picture, because the answer is not the same in both: flat, a screen of photographs is what the
   * view is for (absent is on); as solids, the pictures wrap every face of every block and what is
   * being read is usually the shape of the field rather than what is in it (absent is off).
   */
  pictures?: boolean;
  solidPictures?: boolean;
  /** How wide a card is on the screen, in css px, before it shows its picture, in both kinds; absent is the usual. */
  pictureWidth?: number;
  /**
   * Whether the picture of solids turns on its own, slowly, whenever it is left alone. Absent is
   * still - a picture that will not hold still is no good for reading a chart, so it is asked for.
   */
  spin?: boolean;
  /**
   * Whether the picture stands on a bare ground - black under the dark theme, white under the light
   * one - rather than on the panel it sits in. Absent is the panel.
   */
  bare?: boolean;
  /** the colours the cards are painted with (visual/palette.ts); absent is the first palette */
  palette?: string;
}

/** How a map draws the nodes: one mark each, or a picture of how thickly they lie. */
export type MapMarks = "pins" | "dots" | "heat" | "clusters" | "countries" | "rods";

/**
 * How the world itself looks, as against what is drawn on it - the Look panel. Everything here is
 * absent by default and falls back to what the view thinks best (see mapStyle in MapView.tsx), so
 * an older saved query opens looking exactly as it did and a new one opens looking good.
 *
 * The numbers are what a slider holds rather than what a shader wants: whole numbers on a scale
 * somebody can read, converted where they are used.
 */
export interface MapStyle {
  /** how far the air glows past the globe's edge, 0..100 of its radius; 0 is none */
  atmosphere?: number;
  /** null takes the theme's accent */
  atmosphereColor?: string | null;
  /** paint the land as land and the water as water, rather than the ball being one colour */
  land?: boolean;
  /** and how far it stands out of the water, 0..100 (of a hundredth of the globe's radius) */
  landColor?: string | null;
  oceanColor?: string | null;
  /** how hard the light falls across the ball, 0..100 - kept only for queries saved before there was a light */
  shading?: number;
  /** where the light comes from, seen from the camera: 0..360 round, -90..90 up */
  lightAround?: number;
  lightUp?: number;
  /** how bright the lit side is, 0..300; how much reaches the dark side, 0..100 */
  brightness?: number;
  ambient?: number;
  /** the highlight: how strong (0..150), how tight (0..100), and how much of it the land gets (0..100) */
  specular?: number;
  shine?: number;
  landShine?: number;
  /** the coastlines and borders: drawn at all, in what, and how thick (in tenths of a pixel) */
  lines?: boolean;
  lineColor?: string | null;
  lineWidth?: number;
  /** a photograph of the Earth on the globe: off, the daylit one, the city lights, or both by the light */
  earth?: "off" | "day" | "night" | "both" | "moon";
  /** which colours a rod is painted by its height: the incandescent scale, or the query's palette */
  rodColors?: "heat" | "palette";
  /** the rods: how tall the tallest is (0..100), how thick they are in pixels, and how wide a patch each stands for in tenths of a degree */
  rodHeight?: number;
  rodWidth?: number;
  rodCell?: number;
}

/**
 * The word cloud: which text the words are read from, and how the cloud is drawn from them.
 *
 * The words come out of the property's word index rather than out of its text, so what can be
 * asked for is bounded by what the index kept - words below the property's minimum length were
 * never stored, and nothing here can bring them back. Common words are stored as any other.
 */
export interface CloudDefinition {
  /** the text property whose words are counted; null until the view has found one */
  property: string | null;
  /**
   * What a word's size is drawn from. `documents` is how many nodes of the result hold it and
   * `occurrences` how many times it appears in them; `distinctive` divides the first by how common
   * the word is in the whole type, which is what tells the words this result is about from the
   * words everything is written with.
   */
  weigh: "documents" | "occurrences" | "distinctive";
  /** how many words the cloud draws at most */
  maxWords: number;
  /** a word held by fewer nodes than this is left out */
  minDocuments: number;
  /** a word shorter than this is left out, on top of the index's own minimum */
  minWordLength: number;
  /** words to leave out whatever their count - the markup and boilerplate the index holds too */
  ignore: string[];
  /**
   * Whether the words that are nothing but digits are left out - years, prices, part numbers, and
   * the halves the tokenizer split a decimal into. Absent is off, so a saved query from before this
   * existed keeps counting them. Applied where the counting happens rather than on what came back,
   * so asking for a hundred words still gives a hundred words.
   */
  excludeNumbers?: boolean;
  /** the colours (visual/palette.ts); absent is the first palette */
  palette?: string;
  /** how the words are coloured: by weight along a ramp, or one hue per word */
  colorBy?: "weight" | "word";
  /** the words laid out in a spiral, or listed as bars with their counts */
  shape?: "cloud" | "bars";
  /** how far the largest word outgrows the smallest, 1..10; absent is the middle */
  contrast?: number;
  /** whether the words all sit level, rather than some of them turned on their side */
  upright?: boolean;
}

/** The map: where the nodes are placed from, how they are drawn, and what the world under them looks like. */
export interface MapDefinition {
  /** the geo coordinate property the points are placed by; null until the view has found one */
  property: string | null;
  marks: MapMarks;
  /** the property whose values colour the pins and the dots; null is one colour for all of them */
  colorProperty: string | null;
  colorMode: string;
  /** the colours (visual/palette.ts); absent is the first palette */
  palette?: string;
  /** the globe rather than the flat map */
  globe: boolean;
  /** the flat map's projection: equirectangular | mercator | natural */
  projection: string;
  /** how large one mark is drawn, in pixels; absent is the mark's own default */
  /**
   * How large a PIN is drawn. Its own number rather than `size`, which dots use: a dot is a few
   * pixels and a pin is a marker you are meant to be able to look at, so one slider serving both
   * left whichever was chosen second wearing the other's setting.
   */
  pinSize?: number;
  size?: number;
  /** how far a point's heat spreads, in pixels */
  radius?: number;
  /** how wide one cluster's square is, in pixels */
  cell?: number;
  /** the legend beside the map */
  legend: boolean;
  /** the lines of latitude and longitude under the countries */
  graticule?: boolean;
  /** whether the globe turns slowly on its own whenever it is left alone */
  spin?: boolean;
  /** the map on a bare ground rather than on the panel it sits in (see the visual pivot's own) */
  bare?: boolean;
  /** how the world itself is drawn; absent is the view's own taste */
  style?: MapStyle;
  /** whether the Look panel is unfolded */
  look?: boolean;
}

export interface SavedQuery {
  id: string;
  /** A name someone typed; null is a name made from the query itself, which follows it as it changes. */
  name: string | null;
  /** null until the model is known: the base type, whatever it is called in this database. */
  typeId: string | null;
  text: string;
  /**
   * How each word of the text is matched, and whether all of them have to be there. Both are
   * absent in a save written before they existed, which reads as the search the box has always
   * run: every word a prefix, every word required.
   */
  match?: SearchMatch;
  anyWord?: boolean;
  semanticRatio: number | null;
  minimumSimilarity: number | null;
  selections: FacetSelection[];
  showFacets: boolean;
  propertyScope?: PropertyScope;
  /**
   * The semantic ratio / minimum similarity panel: true or false is a choice someone made on this
   * query, null is no choice at all - the panel then follows the database, open wherever there is an
   * AI provider to search with. Same shape as the two knobs it holds, where null is the database's
   * own default rather than a value.
   */
  showSemantic?: boolean | null;
  mode: QueryMode;
  hitsView: HitsView;
  /** the table view with its cells open for typing; off unless someone asked for it */
  editCells?: boolean;
  /**
   * Drag to select: a drag over the hits, the cards or the map draws a rectangle that selects what
   * it touches, instead of dragging the picture (see marquee.tsx). Off unless someone asked for it,
   * and remembered with the query like the other switches of its views.
   */
  dragSelect?: boolean;
  sort: { key: string; descending: boolean } | null;
  pageSize: number;
  /** The columns of the table view, by column key, in order; null is the type's own set of them. */
  columns: string[] | null;
  /** The summaries' definitions, null until their view has been opened; dropped when the type changes. */
  pivot: PivotDefinition | null;
  groups: GroupByDefinition | null;
  visual: VisualDefinition | null;
  map: MapDefinition | null;
  cloud: CloudDefinition | null;
}

export interface QueryTabs {
  active: string;
  queries: SavedQuery[];
  /**
   * What the saved set was written by. Bumped only when a field has to be reinterpreted rather than
   * merely added: a value an older page wrote means something else now, and migrate says what. An
   * absent version is anything written before this was kept.
   */
  version?: number;
}

/** see QueryTabs.version and migrateTabs */
const tabsVersion = 1;

const storageKey = (storeId: string) => "queryTabs:" + storeId;

export function newQuery(): SavedQuery {
  return {
    id: crypto.randomUUID(),
    name: null,
    typeId: null,
    text: "",
    match: "wildcard",
    anyWord: false,
    semanticRatio: null,
    minimumSimilarity: null,
    selections: [],
    showFacets: false,
    propertyScope: "subtypes",
    showSemantic: null, // no choice made: the panel follows the database
    mode: "search",
    hitsView: "list",
    editCells: false,
    dragSelect: false,
    sort: null,
    pageSize: 25,
    columns: null,
    pivot: null,
    groups: null,
    visual: null,
    map: null,
    cloud: null,
  };
}

/** The tabs as they were left, or a single fresh one. Anything unreadable is a fresh one too. */
export function loadTabs(storeId: string): QueryTabs {
  try {
    const raw = localStorage.getItem(storageKey(storeId));
    if (raw) {
      const parsed = JSON.parse(raw) as Partial<QueryTabs>;
      if (Array.isArray(parsed.queries) && parsed.queries.length > 0) {
        // a field added later is missing from an older save; the fresh query supplies it
        const queries = parsed.queries.map((q) => migrate(migrateTabs({ ...newQuery(), ...q }, parsed.version ?? 0)));
        const active = queries.some((q) => q.id === parsed.active) ? parsed.active! : queries[0].id;
        return { active, queries, version: tabsVersion };
      }
    }
  } catch {
    // fall through to a fresh set
  }
  const first = newQuery();
  return { active: first.id, queries: [first], version: tabsVersion };
}

/**
 * A saved query whose fields have to be read the way the page that wrote them meant them.
 *
 * Version 1: the semantic panel used to start closed everywhere, so every query was saved with
 * showSemantic false whether or not anyone had touched it. It follows the database now, and a false
 * from before that cannot be told apart from a choice - so they are all dropped back to "no choice",
 * once. A false written since is a choice and is kept, which is what the version is for.
 */
function migrateTabs(q: SavedQuery, version: number): SavedQuery {
  if (version < 1 && q.showSemantic === false) return { ...q, showSemantic: null };
  return q;
}

/**
 * A saved query written by an older page, brought up to date.
 *
 * "select" used to be a mode of its own: the hits as a table of chosen columns, beside a search that
 * could only show the type's own. The table view chooses its columns now, so a saved select query is
 * that table - it keeps the columns it had picked.
 */
function migrate(q: SavedQuery): SavedQuery {
  if ((q.mode as string) === "select") return { ...q, mode: "search", hitsView: "table" };
  return q;
}

export function saveTabs(storeId: string, tabs: QueryTabs) {
  try {
    // stamped here rather than carried through the page's state, so a set rebuilt anywhere still
    // says which page wrote it
    localStorage.setItem(storageKey(storeId), JSON.stringify({ ...tabs, version: tabsVersion }));
  } catch {
    // storage full or unavailable: the page still works, it just will not remember
  }
}
