/**
 * @file office-themes.ts
 * 虛擬辦公室 3D 場景的 5 種風格配色、燈光設定、角色造型與極輕量程序地板紋理。
 * 紋理僅用 64×64 Canvas 在記憶體繪製一次，不依賴外部圖片檔案，載入為零延遲。
 */
import * as THREE from 'three';

/** 角色代號對應的衣服顏色；角色選擇按鈕與 3D 角色上衣共用此配色，鍵名須與 OFFICE_AVATARS 一致。 */
export const AVATAR_COLORS: Record<string, number> = {
  a1: 0xe57373,
  a2: 0x64b5f6,
  a3: 0x81c784,
  a4: 0xffb74d,
  a5: 0xba68c8,
  a6: 0x4db6ac,
  a7: 0xf06292,
  a8: 0x90a4ae,
};

/** 3D 角色外觀細節設定。 */
export interface AvatarStyle {
  /** 上衣顏色。 */
  shirt: number;
  /** 褲子顏色。 */
  pants: number;
  /** 膚色。 */
  skin: number;
  /** 髮色。 */
  hair: number;
  /** 髮型樣式。 */
  hairStyle: 'short' | 'bob' | 'spiky' | 'bun';
}

/** 8 款預設 3D 角色造型，與 OFFICE_AVATARS 一一對應。 */
export const AVATAR_STYLES: Record<string, AvatarStyle> = {
  a1: { shirt: AVATAR_COLORS.a1, pants: 0x334155, skin: 0xf6c9a5, hair: 0x3b261d, hairStyle: 'bob' },
  a2: { shirt: AVATAR_COLORS.a2, pants: 0x1e293b, skin: 0xf2c19c, hair: 0x1f2937, hairStyle: 'short' },
  a3: { shirt: AVATAR_COLORS.a3, pants: 0x3f4e4f, skin: 0xf5cca9, hair: 0x5c3a21, hairStyle: 'spiky' },
  a4: { shirt: AVATAR_COLORS.a4, pants: 0x2c3e50, skin: 0xe8b08a, hair: 0x2b1d14, hairStyle: 'short' },
  a5: { shirt: AVATAR_COLORS.a5, pants: 0x312e81, skin: 0xf7d0b0, hair: 0x4a2c2a, hairStyle: 'bun' },
  a6: { shirt: AVATAR_COLORS.a6, pants: 0x1f2937, skin: 0xf1be98, hair: 0x1e1b18, hairStyle: 'bob' },
  a7: { shirt: AVATAR_COLORS.a7, pants: 0x374151, skin: 0xf8d4b4, hair: 0x6b3e26, hairStyle: 'bun' },
  a8: { shirt: AVATAR_COLORS.a8, pants: 0x111827, skin: 0xe6b48e, hair: 0x475569, hairStyle: 'spiky' },
};

/** 地板紋理花色類型。 */
export type FloorPattern = 'plank' | 'carpet' | 'tile' | 'metal';

/** 單一辦公室 3D 主題完整配色與光源參數。 */
export interface OfficeThemePalette {
  /** 畫布背景色。 */
  background: number;
  /** 半球光天空色。 */
  hemiSky: number;
  /** 半球光地面反射色。 */
  hemiGround: number;
  /** 半球光強度。 */
  hemiIntensity: number;
  /** 主方向光顏色。 */
  sunColor: number;
  /** 主方向光強度。 */
  sunIntensity: number;
  /** 各區塊地板主色與紋理花色。 */
  floors: Record<'desk' | 'meeting' | 'pantry' | 'entrance', { base: number; accent: number; pattern: FloorPattern }>;
  /** 外牆牆面色。 */
  wallBody: number;
  /** 牆頂壓條色。 */
  wallCap: number;
  /** 牆底踢腳板色。 */
  wallBaseboard: number;
  /** 室內玻璃隔間色調。 */
  glassTint: number;
  /** 室內隔間金屬框架色。 */
  glassFrame: number;
  /** 辦公桌桌面色。 */
  deskTop: number;
  /** 辦公桌桌腳色。 */
  deskLeg: number;
  /** 螢幕自發光色。 */
  screenGlow: number;
  /** 辦公椅布料主色。 */
  chairSeat: number;
  /** 會議桌木紋／金屬色。 */
  meetingTable: number;
  /** 沙發主色。 */
  sofaFabric: number;
  /** 地毯主色。 */
  rugColor: number;
  /** 地毯邊框色。 */
  rugBorder: number;
}

/** 5 款地圖主題配色定義，鍵名須與後端 OfficeRules.Themes 一致。 */
export const OFFICE_THEME_PALETTES: Record<string, OfficeThemePalette> = {
  wood: {
    background: 0x1e2430,
    hemiSky: 0xfff8ef,
    hemiGround: 0x8d7b68,
    hemiIntensity: 1.05,
    sunColor: 0xfff5e4,
    sunIntensity: 1.15,
    floors: {
      desk: { base: 0xdcc3a1, accent: 0xc8aa82, pattern: 'plank' },
      meeting: { base: 0x3b6e8c, accent: 0x315c76, pattern: 'carpet' },
      pantry: { base: 0xf0e9dc, accent: 0xdfd3be, pattern: 'tile' },
      entrance: { base: 0xd9d0c3, accent: 0xc5b9a8, pattern: 'tile' },
    },
    wallBody: 0xf4f1ea,
    wallCap: 0x4a5568,
    wallBaseboard: 0x8b6b4a,
    glassTint: 0xbfe3ff,
    glassFrame: 0x475569,
    deskTop: 0xf8fafc,
    deskLeg: 0x64748b,
    screenGlow: 0x38bdf8,
    chairSeat: 0x0284c7,
    meetingTable: 0x92400e,
    sofaFabric: 0x0f766e,
    rugColor: 0xb91c1c,
    rugBorder: 0xfbbf24,
  },
  carpet: {
    background: 0x161f2e,
    hemiSky: 0xeff6ff,
    hemiGround: 0x64748b,
    hemiIntensity: 1.0,
    sunColor: 0xf8fafc,
    sunIntensity: 1.1,
    floors: {
      desk: { base: 0x64748b, accent: 0x55647a, pattern: 'carpet' },
      meeting: { base: 0x334155, accent: 0x273446, pattern: 'carpet' },
      pantry: { base: 0xe2e8f0, accent: 0xcbd5e1, pattern: 'tile' },
      entrance: { base: 0x94a3b8, accent: 0x7e8fa6, pattern: 'plank' },
    },
    wallBody: 0xdce4ee,
    wallCap: 0x1e293b,
    wallBaseboard: 0x334155,
    glassTint: 0x93c5fd,
    glassFrame: 0x1e293b,
    deskTop: 0xf1f5f9,
    deskLeg: 0x334155,
    screenGlow: 0x38bdf8,
    chairSeat: 0x2563eb,
    meetingTable: 0x6b3a1f,
    sofaFabric: 0x1d4ed8,
    rugColor: 0x334155,
    rugBorder: 0x38bdf8,
  },
  dark: {
    background: 0x0b0f17,
    hemiSky: 0x94a3b8,
    hemiGround: 0x1e293b,
    hemiIntensity: 0.85,
    sunColor: 0xcbe8ff,
    sunIntensity: 1.0,
    floors: {
      desk: { base: 0x272d3a, accent: 0x1f2430, pattern: 'carpet' },
      meeting: { base: 0x1e293b, accent: 0x162032, pattern: 'carpet' },
      pantry: { base: 0x333a49, accent: 0x292f3c, pattern: 'tile' },
      entrance: { base: 0x1f2532, accent: 0x171c26, pattern: 'metal' },
    },
    wallBody: 0x2d3748,
    wallCap: 0x0f172a,
    wallBaseboard: 0x06b6d4,
    glassTint: 0x22d3ee,
    glassFrame: 0x0f172a,
    deskTop: 0x334155,
    deskLeg: 0x0f172a,
    screenGlow: 0x22d3ee,
    chairSeat: 0x7c3aed,
    meetingTable: 0x1e293b,
    sofaFabric: 0x4f46e5,
    rugColor: 0x312e81,
    rugBorder: 0x22d3ee,
  },
  park: {
    background: 0x1b2920,
    hemiSky: 0xf7fee7,
    hemiGround: 0x6b8e63,
    hemiIntensity: 1.1,
    sunColor: 0xfffbeb,
    sunIntensity: 1.2,
    floors: {
      desk: { base: 0xe3d2b4, accent: 0xceb893, pattern: 'plank' },
      meeting: { base: 0x4d7c5d, accent: 0x406b4f, pattern: 'carpet' },
      pantry: { base: 0xede6d6, accent: 0xd9cdb6, pattern: 'tile' },
      entrance: { base: 0xc7d3c0, accent: 0xb1c1a9, pattern: 'tile' },
    },
    wallBody: 0xfaf7e8,
    wallCap: 0x365314,
    wallBaseboard: 0x65a30d,
    glassTint: 0xbbf7d0,
    glassFrame: 0x3f6212,
    deskTop: 0xfefce8,
    deskLeg: 0x713f12,
    screenGlow: 0x34d399,
    chairSeat: 0x15803d,
    meetingTable: 0xa16207,
    sofaFabric: 0xd97706,
    rugColor: 0x15803d,
    rugBorder: 0xfacc15,
  },
  space: {
    background: 0x09111f,
    hemiSky: 0xbae6fd,
    hemiGround: 0x1e293b,
    hemiIntensity: 0.95,
    sunColor: 0xe0f2fe,
    sunIntensity: 1.15,
    floors: {
      desk: { base: 0x475569, accent: 0x364254, pattern: 'metal' },
      meeting: { base: 0x1e3a5f, accent: 0x152c4a, pattern: 'metal' },
      pantry: { base: 0xcbdcf5, accent: 0xb4cbe9, pattern: 'tile' },
      entrance: { base: 0x334155, accent: 0xf59e0b, pattern: 'metal' },
    },
    wallBody: 0x52627a,
    wallCap: 0x0f172a,
    wallBaseboard: 0x38bdf8,
    glassTint: 0x38bdf8,
    glassFrame: 0x0f172a,
    deskTop: 0xe2e8f0,
    deskLeg: 0x1e293b,
    screenGlow: 0x38bdf8,
    chairSeat: 0x0ea5e9,
    meetingTable: 0x334155,
    sofaFabric: 0x0284c7,
    rugColor: 0x1e3a8a,
    rugBorder: 0x38bdf8,
  },
};

/**
 * 取得指定主題的 3D 配色；未知主題回退為 wood。
 * @param theme 主題代碼。
 * @returns 對應的 3D 主題配色物件。
 */
export function getOfficeThemePalette(theme: string): OfficeThemePalette {
  return OFFICE_THEME_PALETTES[theme] ?? OFFICE_THEME_PALETTES.wood;
}

const toCss = (hex: number) => `#${hex.toString(16).padStart(6, '0')}`;

/**
 * 在記憶體中繪製 64×64 地板重複紋理，讓單一格面具備柔和木紋、方格地毯、磁磚或太空艙金屬板質感。
 * @param base 主色。
 * @param accent 紋理與縫線色。
 * @param pattern 花色類型。
 * @returns 已設好色彩空間與過濾模式的 CanvasTexture。
 */
export function createFloorTileTexture(base: number, accent: number, pattern: FloorPattern): THREE.CanvasTexture {
  const size = 64;
  const canvas = document.createElement('canvas');
  canvas.width = size;
  canvas.height = size;
  const ctx = canvas.getContext('2d')!;
  ctx.fillStyle = toCss(base);
  ctx.fillRect(0, 0, size, size);

  if (pattern === 'plank') {
    ctx.fillStyle = toCss(accent);
    for (const y of [15, 31, 47, 63]) ctx.fillRect(0, y, size, 1.5);
    ctx.fillRect(20, 0, 1.5, 16);
    ctx.fillRect(46, 16, 1.5, 16);
    ctx.fillRect(14, 32, 1.5, 16);
    ctx.fillRect(40, 48, 1.5, 16);
  } else if (pattern === 'carpet') {
    ctx.fillStyle = toCss(accent);
    ctx.fillRect(0, 0, 32, 32);
    ctx.fillRect(32, 32, 32, 32);
    ctx.strokeStyle = 'rgba(0,0,0,0.08)';
    ctx.lineWidth = 2;
    ctx.strokeRect(1, 1, size - 2, size - 2);
  } else if (pattern === 'tile') {
    ctx.fillStyle = toCss(accent);
    ctx.fillRect(0, 0, 32, 32);
    ctx.fillRect(32, 32, 32, 32);
    ctx.strokeStyle = 'rgba(0,0,0,0.12)';
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    ctx.moveTo(32, 0);
    ctx.lineTo(32, size);
    ctx.moveTo(0, 32);
    ctx.lineTo(size, 32);
    ctx.stroke();
  } else {
    // 金屬甲板板塊與角落鉚釘
    ctx.strokeStyle = toCss(accent);
    ctx.lineWidth = 2;
    ctx.strokeRect(2, 2, size - 4, size - 4);
    ctx.fillStyle = 'rgba(255,255,255,0.16)';
    for (const [rx, ry] of [[8, 8], [56, 8], [8, 56], [56, 56]]) {
      ctx.fillRect(rx - 1.5, ry - 1.5, 3, 3);
    }
  }

  const texture = new THREE.CanvasTexture(canvas);
  texture.colorSpace = THREE.SRGBColorSpace;
  texture.anisotropy = 4;
  return texture;
}
