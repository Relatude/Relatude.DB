import { bodyStroke, cornerOfBox } from "./look";
import { headerHeight } from "./model";

export type Rgba = [number, number, number, number];

const scratch = document.createElement("canvas").getContext("2d", { willReadFrequently: true })!;
scratch.canvas.width = scratch.canvas.height = 1;
const colors = new Map<string, Rgba>();
/** Any CSS colour as straight rgba, 0 to 1. */
export function rgba(css: string): Rgba {
  let c = colors.get(css);
  if (!c) {
    scratch.clearRect(0, 0, 1, 1);
    scratch.fillStyle = "#000";
    scratch.fillStyle = css;
    scratch.fillRect(0, 0, 1, 1);
    const d = scratch.getImageData(0, 0, 1, 1).data;
    c = [d[0] / 255, d[1] / 255, d[2] / 255, d[3] / 255];
    colors.set(css, c);
  }
  return c;
}

/** Floats to a vertex of the lines: place, normal, distance along, half the width signed by the side it is on (0 in a filled shape), dash, gap, colour. */
export const lineFloats = 12;

/** A picture to draw, in device pixels, with what is laid over it in the box's own units. */
export interface SpriteDraw {
  /** null draws the plain shape of a box whose picture is not made yet */
  texture: WebGLTexture | null;
  x: number;
  y: number;
  w: number;
  h: number;
  /** how much of the texture the picture fills */
  u: number;
  v: number;
  alpha: number;
  /** device pixels to a unit of the drawing */
  scale: number;
  box: BoxDraw | null;
}
export interface BoxDraw {
  w: number;
  h: number;
  /** how far the picture reaches out past the box */
  pad: number;
  head: Rgba;
  dashed: boolean;
  selected: boolean;
  /** the top and bottom of the row under the pointer */
  hover: [number, number] | null;
}

export interface DiagramGl {
  begin(width: number, height: number): void;
  setColors(c: { stage: Rgba; panel: Rgba; border: Rgba; accent: Rgba; hover: Rgba }): void;
  setLines(vertices: Float32Array, indexes: Uint32Array): void;
  /** Draws the lines for a view in device pixels. */
  lines(x: number, y: number, scale: number): void;
  sprite(s: SpriteDraw): void;
  /** A texture of the canvas' top left w by h pixels. */
  texture(source: HTMLCanvasElement, w: number, h: number): WebGLTexture | null;
  free(texture: WebGLTexture): void;
  maxTexture: number;
  dispose(): void;
}

const lineVertex = `#version 300 es
precision highp float;
layout(location=0) in vec2 place;
layout(location=1) in vec2 normal;
layout(location=2) in vec2 along; // distance along the line, half its width signed by side
layout(location=3) in vec2 dash;
layout(location=4) in vec4 color;
uniform vec2 screen;
uniform vec3 view;
out float across;
out float s;
flat out float halfWidth;
flat out vec2 dashes;
flat out vec4 ink;
void main() {
  float w = abs(along.y) * view.z;
  halfWidth = max(w, 0.5);
  float reach = along.y == 0.0 ? 0.0 : halfWidth + 1.0;
  across = sign(along.y) * reach;
  s = along.x;
  dashes = dash;
  // thinner than a pixel is a fainter pixel, though never so faint that the line is lost
  float faint = along.y == 0.0 ? 1.0 : clamp(w / 0.5, 0.35, 1.0);
  ink = vec4(color.rgb, 1.0) * color.a * faint;
  vec2 p = place * view.z + view.xy + normal * reach;
  gl_Position = vec4(p / screen * vec2(2.0, -2.0) + vec2(-1.0, 1.0), 0.0, 1.0);
}`;

const lineFragment = `#version 300 es
precision highp float;
in float across;
in float s;
flat in float halfWidth;
flat in vec2 dashes;
flat in vec4 ink;
uniform vec3 view;
out vec4 result;
void main() {
  float cover = clamp(halfWidth + 0.5 - abs(across), 0.0, 1.0);
  if (dashes.y > 0.0) {
    float period = dashes.x + dashes.y;
    float at = mod(s, period);
    float on = clamp(min(at, dashes.x - at) * view.z + 0.5, 0.0, 1.0);
    // dashes too fine to tell apart are an even tone
    cover *= mix(dashes.x / period, on, clamp(period * view.z - 1.5, 0.0, 1.0));
  }
  result = ink * cover;
}`;

const spriteVertex = `#version 300 es
precision highp float;
layout(location=0) in vec2 corner;
uniform vec2 screen;
uniform vec4 rect;
uniform vec3 box; // w, h, pad
uniform vec2 filled;
out vec2 uv;
out vec2 at;
void main() {
  uv = corner * filled;
  at = corner * (box.xy + 2.0 * box.z) - box.z;
  vec2 p = rect.xy + corner * rect.zw;
  gl_Position = vec4(p / screen * vec2(2.0, -2.0) + vec2(-1.0, 1.0), 0.0, 1.0);
}`;

const spriteFragment = `#version 300 es
precision highp float;
in vec2 uv;
in vec2 at;
uniform sampler2D picture;
uniform vec3 box;
uniform float scale;
uniform float alpha;
uniform ivec4 kind; // has a picture, is a box, is selected, has a dashed edge
uniform vec2 row;
uniform vec4 panel;
uniform vec4 border;
uniform vec4 head;
uniform vec4 accent;
uniform vec4 hover;
out vec4 result;
const float radius = ${cornerOfBox.toFixed(1)};
vec4 over(vec4 under, vec4 color, float cover) {
  float a = color.a * cover;
  return vec4(color.rgb * a + under.rgb * (1.0 - a), a + under.a * (1.0 - a));
}
void main() {
  vec4 c = kind.x == 1 ? texture(picture, uv) : vec4(0.0);
  if (kind.y == 1) {
    vec2 q = abs(at - box.xy * 0.5) - box.xy * 0.5 + radius;
    float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
    if (kind.x == 0) {
      float inside = clamp(0.5 - d * scale, 0.0, 1.0);
      c = over(c, at.y < ${headerHeight.toFixed(1)} ? head : panel, inside);
      c = over(c, border, clamp((${(bodyStroke / 2).toFixed(2)} - abs(d)) * scale + 0.5, 0.0, 1.0) * step(${headerHeight.toFixed(1)}, at.y));
    }
    if (row.y > row.x && at.x > 4.0 && at.x < box.x - 4.0 && at.y > row.x && at.y < row.y) c = over(c, hover, 1.0);
    if (kind.z == 1) {
      float ring = clamp((1.25 - abs(d)) * scale + 0.5, 0.0, 1.0);
      if (kind.w == 1) {
        float along = q.y > q.x ? at.x : at.y;
        float m = mod(along, 8.0);
        ring *= clamp(min(m, 5.0 - m) * scale + 0.5, 0.0, 1.0);
      }
      c = over(c, accent, ring);
    }
  }
  result = c * alpha;
}`;

export function createDiagramGl(canvas: HTMLCanvasElement): DiagramGl | null {
  const context = canvas.getContext("webgl2", { antialias: true, alpha: false, powerPreference: "high-performance" });
  if (!context) return null;
  const gl = context;

  function program(vertex: string, fragment: string) {
    const p = gl.createProgram()!;
    for (const [type, source] of [
      [gl.VERTEX_SHADER, vertex],
      [gl.FRAGMENT_SHADER, fragment],
    ] as const) {
      const s = gl.createShader(type)!;
      gl.shaderSource(s, source);
      gl.compileShader(s);
      gl.attachShader(p, s);
      gl.deleteShader(s);
    }
    gl.linkProgram(p);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS) && !gl.isContextLost()) throw new Error("The diagram's shader: " + (gl.getAttachedShaders(p) ?? []).map((s) => gl.getShaderInfoLog(s)).join("\n"));
    return p;
  }
  const lineProgram = program(lineVertex, lineFragment);
  const spriteProgram = program(spriteVertex, spriteFragment);
  const at = (p: WebGLProgram, name: string) => gl.getUniformLocation(p, name);
  const line = { screen: at(lineProgram, "screen"), view: at(lineProgram, "view") };
  const sprite = Object.fromEntries(["screen", "rect", "filled", "box", "scale", "alpha", "kind", "row", "panel", "border", "head", "accent", "hover"].map((n) => [n, at(spriteProgram, n)]));

  const lineArray = gl.createVertexArray();
  const lineBuffer = gl.createBuffer();
  const lineIndexes = gl.createBuffer();
  gl.bindVertexArray(lineArray);
  gl.bindBuffer(gl.ARRAY_BUFFER, lineBuffer);
  let offset = 0;
  [2, 2, 2, 2, 4].forEach((size, i) => {
    gl.enableVertexAttribArray(i);
    gl.vertexAttribPointer(i, size, gl.FLOAT, false, lineFloats * 4, offset);
    offset += size * 4;
  });
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, lineIndexes);

  const quad = gl.createVertexArray();
  const quadBuffer = gl.createBuffer();
  gl.bindVertexArray(quad);
  gl.bindBuffer(gl.ARRAY_BUFFER, quadBuffer);
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([0, 0, 1, 0, 0, 1, 1, 1]), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  gl.bindVertexArray(null);

  gl.enable(gl.BLEND);
  gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
  let indexCount = 0;
  let size: [number, number] = [1, 1];
  let stage: Rgba = [0, 0, 0, 1];
  let drawing: "lines" | "sprites" | null = null;

  return {
    maxTexture: Math.min(8192, gl.getParameter(gl.MAX_TEXTURE_SIZE) as number),
    begin(width, height) {
      size = [width, height];
      gl.viewport(0, 0, width, height);
      gl.clearColor(stage[0], stage[1], stage[2], 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      drawing = null;
    },
    setColors(c) {
      stage = c.stage;
      gl.useProgram(spriteProgram);
      gl.uniform4fv(sprite.panel, c.panel);
      gl.uniform4fv(sprite.border, c.border);
      gl.uniform4fv(sprite.accent, c.accent);
      gl.uniform4fv(sprite.hover, c.hover);
      drawing = null;
    },
    setLines(vertices, indexes) {
      gl.bindVertexArray(lineArray);
      gl.bindBuffer(gl.ARRAY_BUFFER, lineBuffer);
      gl.bufferData(gl.ARRAY_BUFFER, vertices, gl.DYNAMIC_DRAW);
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indexes, gl.DYNAMIC_DRAW);
      indexCount = indexes.length;
      drawing = null;
    },
    lines(x, y, scale) {
      if (indexCount === 0) return;
      gl.useProgram(lineProgram);
      gl.bindVertexArray(lineArray);
      gl.uniform2f(line.screen, size[0], size[1]);
      gl.uniform3f(line.view, x, y, scale);
      gl.drawElements(gl.TRIANGLES, indexCount, gl.UNSIGNED_INT, 0);
      drawing = "lines";
    },
    sprite(s) {
      if (drawing !== "sprites") {
        gl.useProgram(spriteProgram);
        gl.bindVertexArray(quad);
        gl.uniform2f(sprite.screen, size[0], size[1]);
        drawing = "sprites";
      }
      if (s.texture) gl.bindTexture(gl.TEXTURE_2D, s.texture);
      const b = s.box;
      gl.uniform4f(sprite.rect, s.x, s.y, s.w, s.h);
      gl.uniform2f(sprite.filled, s.u, s.v);
      gl.uniform1f(sprite.alpha, s.alpha);
      gl.uniform4i(sprite.kind, s.texture ? 1 : 0, b ? 1 : 0, b?.selected ? 1 : 0, b?.dashed ? 1 : 0);
      if (b) {
        gl.uniform1f(sprite.scale, s.scale);
        gl.uniform3f(sprite.box, b.w, b.h, b.pad);
        gl.uniform2f(sprite.row, b.hover ? b.hover[0] : 0, b.hover ? b.hover[1] : 0);
        if (!s.texture) gl.uniform4fv(sprite.head, b.head);
      }
      gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
    },
    texture(source, w, h) {
      const t = gl.createTexture();
      if (!t) return null;
      gl.bindTexture(gl.TEXTURE_2D, t);
      gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, source);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
      gl.generateMipmap(gl.TEXTURE_2D);
      return t;
    },
    free: (t) => gl.deleteTexture(t),
    dispose() {
      for (const b of [lineBuffer, lineIndexes, quadBuffer]) gl.deleteBuffer(b);
      for (const v of [lineArray, quad]) gl.deleteVertexArray(v);
      for (const p of [lineProgram, spriteProgram]) gl.deleteProgram(p);
    },
  };
}
