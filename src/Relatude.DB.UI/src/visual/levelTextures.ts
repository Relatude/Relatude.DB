/**
 * The pictures of the cards as the graphics card holds them, for both renderers (cardField.ts, cardField3d.ts): an
 * array texture a width, a picture a layer. Who gets a place in which is decided outside (cardMedia.ts).
 */

/**
 * The widths a picture is kept in. A card is handed the smallest level at least as wide as it is on
 * the screen, and stretches the last level as far as the zoom goes. The server makes all but the
 * smallest (cardImageLevels there must agree), which is the next one shrunk in the browser: a screen
 * can hold tens of thousands of them, and none is worth a conversion of its own.
 */
export const imageLevels = [16, 64, 128, 256, 512, 1024, 2048] as const;
/** the narrowest the server is asked for */
export const leastFetchedWidth = 64;
/**
 * A picture is this much of the card's height, measured from the top. It is 1: the picture fills the
 * card, edge to edge, and the name is written over the foot of it (see cardLabels) rather than in a
 * strip of the card's own colour below it - a field of cards zoomed into is a field of pictures, and
 * a band of flat colour under every one of them was a band of nothing. It is still a knob rather
 * than a literal 1 because the whole chain is sized by it: the shaders lay the picture over this
 * much of the face, the levels are asked for at this aspect (sizeOfLevel), and the server crops the
 * original to it (UIQuery.cardAdjustment / tileAdjustment, which must agree).
 */
export const imageShare = 1;

/** as many as WebGL 2 lets a texture have; a driver may have fewer, 256 in the worst case */
const maxLayersWanted = 2048;
/** the small pictures lie this many by this many on a layer, as a screen can need far more of them than a texture has layers */
const across = (level: number) => (level === 0 ? 16 : level === 1 ? 4 : 1);
const perLayer = (level: number) => across(level) * across(level);

/** What a fragment shader reads a card's picture with; uLevel0 to uLevel6 are its samplers. */
export const levelsGlsl = `
// where a picture lies that shares its layer with others: held half a texel in from its edge, or its neighbour shows
vec3 packedAt(vec3 uv, int across, vec2 texels) {
  int at = int(uv.z + 0.5);
  vec2 cell = vec2(float(at % across), float((at / across) % across));
  vec2 inside = clamp(uv.xy, 0.5 / texels, 1.0 - 0.5 / texels);
  return vec3((cell + inside) / float(across), float(at / (across * across)));
}
// samplers can only be indexed by a constant, so the level is a switch
vec3 sampleLevel(int level, vec3 uv) {
  switch (level) {
    case 0: return texture(uLevel0, packedAt(uv, ${across(0)}, vec2(${imageLevels[0].toFixed(1)}, ${Math.round(imageLevels[0] * imageShare).toFixed(1)}))).rgb;
    case 1: return texture(uLevel1, packedAt(uv, ${across(1)}, vec2(${imageLevels[1].toFixed(1)}, ${Math.round(imageLevels[1] * imageShare).toFixed(1)}))).rgb;
    case 2: return texture(uLevel2, uv).rgb;
    case 3: return texture(uLevel3, uv).rgb;
    case 4: return texture(uLevel4, uv).rgb;
    case 5: return texture(uLevel5, uv).rgb;
    default: return texture(uLevel6, uv).rgb;
  }
}
// px is how wide the card is: a picture much larger than a small one is read in four places, or its details flicker
vec3 samplePicture(int level, vec3 uv, float px) {
  if (px > 40.0 || level == 0) return sampleLevel(level, uv);
  vec3 a = vec3(0.25 / max(px, 1.0), 0.25 / max(px, 1.0), 0.0);
  vec3 b = vec3(a.x, -a.y, 0.0);
  return 0.25 * (sampleLevel(level, uv + a) + sampleLevel(level, uv - a) + sampleLevel(level, uv + b) + sampleLevel(level, uv - b));
}
`;

export interface LevelTextures {
  /** one layer of nothing, for a sampler with no texture of its own */
  empty: WebGLTexture;
  /** Makes room for this many pictures at a level; those it has already stay where they are. */
  ensure(level: number, pictures: number): void;
  /** How many pictures a level has room for; 0 before ensure. */
  room(level: number): number;
  /** Puts a picture in a place of a level. The bitmap is expected at the level's own size. */
  upload(level: number, at: number, image: ImageBitmap): void;
  /** Binds the levels to texture units from this one on. */
  bind(unit: number, locations: readonly (WebGLUniformLocation | null)[]): void;
  destroy(): void;
}

export function createLevelTextures(gl: WebGL2RenderingContext): LevelTextures {
  const maxLayers = Math.max(1, Math.min(maxLayersWanted, gl.getParameter(gl.MAX_ARRAY_TEXTURE_LAYERS) as number));
  const textures: (WebGLTexture | null)[] = imageLevels.map(() => null);
  const layers: number[] = imageLevels.map(() => 0);
  let resizeCanvas: HTMLCanvasElement | null = null;

  const empty = gl.createTexture()!;
  gl.bindTexture(gl.TEXTURE_2D_ARRAY, empty);
  gl.texStorage3D(gl.TEXTURE_2D_ARRAY, 1, gl.RGBA8, 1, 1, 1);
  gl.texSubImage3D(gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([128, 128, 128, 255]));
  arrayTextureParameters(gl);

  function sizeOfLevel(level: number): [number, number] {
    const w = imageLevels[level];
    return [w, Math.round(w * imageShare)];
  }

  return {
    empty,
    ensure(level, pictures) {
      const wanted = Math.max(1, Math.min(maxLayers, Math.ceil(pictures / perLayer(level))));
      const old = textures[level];
      if (old !== null && layers[level] >= wanted) return;
      const [w, h] = sizeOfLevel(level).map((side) => side * across(level));
      const texture = gl.createTexture()!;
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, texture);
      gl.texStorage3D(gl.TEXTURE_2D_ARRAY, 1, gl.RGBA8, w, h, wanted);
      arrayTextureParameters(gl);
      if (old !== null) {
        // storage cannot grow once made: what the old one holds is copied over
        const from = gl.createFramebuffer()!;
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
        for (let i = 0; i < layers[level]; i++) {
          gl.framebufferTextureLayer(gl.READ_FRAMEBUFFER, gl.COLOR_ATTACHMENT0, old, 0, i);
          gl.copyTexSubImage3D(gl.TEXTURE_2D_ARRAY, 0, 0, 0, i, 0, 0, w, h);
        }
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, null);
        gl.deleteFramebuffer(from);
        gl.deleteTexture(old);
      }
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, null);
      textures[level] = texture;
      layers[level] = wanted;
    },
    room: (level) => layers[level] * perLayer(level),
    upload(level, at, image) {
      const texture = textures[level];
      if (texture === null || at < 0 || at >= layers[level] * perLayer(level)) return;
      const [w, h] = sizeOfLevel(level);
      let source: TexImageSource = image;
      if (image.width !== w || image.height !== h) {
        // not the size asked for (a tiny original the converter would not blow up): drawn to size
        if (resizeCanvas === null) resizeCanvas = document.createElement("canvas");
        resizeCanvas.width = w;
        resizeCanvas.height = h;
        const ctx = resizeCanvas.getContext("2d");
        if (!ctx) return;
        ctx.drawImage(image, 0, 0, w, h);
        source = resizeCanvas;
      }
      const layer = Math.floor(at / perLayer(level));
      const x = (at % across(level)) * w;
      const y = (Math.floor(at / across(level)) % across(level)) * h;
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, texture);
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
      gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
      gl.texSubImage3D(gl.TEXTURE_2D_ARRAY, 0, x, y, layer, w, h, 1, gl.RGBA, gl.UNSIGNED_BYTE, source);
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, null);
    },
    bind(unit, locations) {
      textures.forEach((texture, i) => {
        gl.activeTexture(gl.TEXTURE0 + unit + i);
        gl.bindTexture(gl.TEXTURE_2D_ARRAY, texture ?? empty);
        gl.uniform1i(locations[i], unit + i);
      });
    },
    destroy() {
      gl.deleteTexture(empty);
      for (const texture of textures) if (texture !== null) gl.deleteTexture(texture);
    },
  };
}

export function arrayTextureParameters(gl: WebGL2RenderingContext) {
  gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
}
