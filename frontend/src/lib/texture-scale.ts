/** Centred nearest-neighbour UV scaling with repeat wrap; output dimensions stay fixed. */
export function prepareTextureScale(width: number, height: number) {
  let lastScale = NaN
  const xs = new Uint32Array(width), ys = new Uint32Array(height)
  const output = new Uint8ClampedArray(width * height * 4)
  return (rgba: Uint8ClampedArray, scale: number) => {
    if (scale === 1) return rgba
    if (scale !== lastScale) {
      for (let x = 0; x < width; x++) xs[x] = ((Math.floor((x + 0.5 - width / 2) / scale + width / 2) % width) + width) % width
      for (let y = 0; y < height; y++) ys[y] = ((Math.floor((y + 0.5 - height / 2) / scale + height / 2) % height) + height) % height
      lastScale = scale
    }
    for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
      const source = (ys[y] * width + xs[x]) * 4, target = (y * width + x) * 4
      output[target] = rgba[source]; output[target + 1] = rgba[source + 1]
      output[target + 2] = rgba[source + 2]; output[target + 3] = rgba[source + 3]
    }
    return output
  }
}
