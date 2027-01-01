import { createArranger, gapRadius, type Question } from "./arrange";
import { cornerRadius } from "./router";

const arrange = createArranger(gapRadius + cornerRadius + 1);
onmessage = (e: MessageEvent<Question>) => arrange(e.data, (a) => postMessage(a));
