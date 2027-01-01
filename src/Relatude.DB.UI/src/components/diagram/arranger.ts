import { createArranger, gapRadius, type Answer, type Question } from "./arrange";
import ArrangeWorker from "./arrange.worker?worker&inline";
import { cornerRadius } from "./router";

type Unnumbered<T> = T extends unknown ? Omit<T, "seq"> : never;

export interface Arranger {
  /** Asks for an arrangement, giving up whatever was being worked out. Returns the number its answers carry. */
  arrange(question: Unnumbered<Extract<Question, { kind: "arrange" }>>): number;
  /** Asks for the lines again. While one such question is out only the newest of the others is kept. */
  route(question: Unnumbered<Extract<Question, { kind: "route" }>>): number;
  /** Whether an answer is on its way. */
  busy(): boolean;
  dispose(): void;
}

/** The arranger in its worker, or on the page where a browser or a policy refuses the worker. */
export function startArranger(onAnswer: (answer: Answer) => void): Arranger {
  let seq = 0;
  let out: Question | null = null;
  let next: Question | null = null;
  let worker: Worker | null = null;
  let onPage: ReturnType<typeof createArranger> | null = null;
  let disposed = false;
  // what a worker was last told to arrange: one started in its place has to know the boxes too
  let arrangement: Extract<Question, { kind: "arrange" }> | null = null;

  function received(answer: Answer) {
    if (disposed || out?.seq !== answer.seq) return;
    if (answer.kind === "routes") {
      out = null;
      if (next) {
        const q = next;
        next = null;
        ask(q);
      }
    }
    onAnswer(answer);
  }
  function toPage() {
    worker?.terminate();
    worker = null;
    onPage = createArranger(gapRadius + cornerRadius + 1);
  }
  function start() {
    try {
      worker = new ArrangeWorker();
      worker.onmessage = (e: MessageEvent<Answer>) => received(e.data);
      worker.onerror = (e) => {
        e.preventDefault();
        if (disposed || onPage) return;
        toPage();
        const q = out;
        if (q?.kind === "route" && arrangement) onPage!(arrangement, () => {});
        if (q) ask(q);
      };
    } catch {
      toPage();
    }
  }
  function ask(q: Question) {
    out = q;
    if (onPage) {
      const answer = onPage;
      setTimeout(() => !disposed && out === q && answer(q, received), 0);
    } else worker!.postMessage(q);
  }
  start();

  return {
    arrange(question) {
      const q = { ...question, seq: ++seq };
      // a layout of a large model is seconds of work nobody waits for any more
      if (out?.kind === "arrange" && worker) {
        worker.terminate();
        start();
      }
      next = null;
      arrangement = q;
      ask(q);
      return q.seq;
    },
    route(question) {
      const q = { ...question, seq: ++seq };
      if (!out) ask(q);
      else next = { ...q, gentle: q.gentle && (next?.kind !== "route" || next.gentle) };
      return q.seq;
    },
    busy: () => out !== null,
    dispose() {
      disposed = true;
      worker?.terminate();
      worker = null;
    },
  };
}
