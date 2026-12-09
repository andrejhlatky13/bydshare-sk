/**
 * The "Rozlíšenie" setting: turns it into the bounding box announced in Hello (as screen width and height; no protocol
 * change). The phone fits its screen inside the box without ever upscaling, so the box is a maximum.
 * Port of BydShare.Core.ResolutionPolicy: keep the two in sync.
 */

export type ResolutionMode = 'auto' | '720p' | '1080p' | 'native';

export const RESOLUTION_MODES: readonly ResolutionMode[] = ['auto', '720p', '1080p', 'native'];

/** Auto never asks for less than this on either axis, so the phone's long edge is at least 1280 px. */
export const AUTO_FLOOR_EDGE = 1280;
export const P720_LONG_EDGE = 1280;
export const P1080_LONG_EDGE = 1920;
/** "No limit": larger than any phone; the phone's encoder still caps the result. */
export const NATIVE_BOX = 16384;

export interface Box {
  width: number;
  height: number;
}

const positive = (n: number): number => (Number.isFinite(n) && n > 0 ? Math.round(n) : 0);

/** @param viewportWidth / viewportHeight the receiver's real pixels (CSS size x devicePixelRatio). */
export function targetBox(mode: ResolutionMode, viewportWidth: number, viewportHeight: number): Box {
  switch (mode) {
    case 'auto':
      // Our own pixels, but with a floor so a small viewport (e.g. 416x944) still gets a sharp picture.
      return {
        width: Math.max(positive(viewportWidth), AUTO_FLOOR_EDGE),
        height: Math.max(positive(viewportHeight), AUTO_FLOOR_EDGE),
      };
    case '720p':
      return { width: P720_LONG_EDGE, height: P720_LONG_EDGE };
    case '1080p':
      return { width: P1080_LONG_EDGE, height: P1080_LONG_EDGE };
    case 'native':
      return { width: NATIVE_BOX, height: NATIVE_BOX };
  }
}

export const RESOLUTION_LABELS: Record<ResolutionMode, string> = {
  auto: 'Automaticky',
  '720p': '720p',
  '1080p': '1080p',
  native: 'Pôvodné',
};

/** Same algorithm as the phone's VideoSizing.Compute (fit inside the box, never upscale, multiples of 16); used by tests. */
export function fitEncodeSize(phoneWidth: number, phoneHeight: number, box: Box): Box {
  const scale = Math.min(1, box.width / phoneWidth, box.height / phoneHeight);
  const align = (v: number): number => Math.max(16, Math.floor(v / 16) * 16);
  return { width: align(phoneWidth * scale), height: align(phoneHeight * scale) };
}
