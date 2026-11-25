/**
 * @file office-models.ts
 * 虛擬辦公室的 Three.js Low-Poly 3D 幾何與材質建構器。
 * 地板、外牆、玻璃隔間採用 InstancedMesh 批次繪製以壓低 Draw Calls；所有幾何、材質與紋理集中管理以便切換主題或離開頁面時完整釋放。
 */
import * as THREE from 'three';
import { parseAvatarKey, type AvatarMountKey, type AvatarPropKey, type Facing, type OfficeFurniture, type OfficeMap, type OfficeSeat } from '@/shared/services/office-service';
import { zoneAt } from './office-grid';
import { AVATAR_STYLES, createFloorTileTexture, getOfficeThemePalette, type OfficeThemePalette } from './office-themes';

/** 坐騎可動部件參考（例如柯基小腿、飛龍翅膀）。 */
export interface MountAnimParts {
  /** 動畫類型：四足奔跑或雙翼拍動。 */
  kind: 'legs' | 'wings';
  /** 左側（或左前）活動部件。 */
  leftA: THREE.Object3D;
  /** 右側（或右前）活動部件。 */
  rightA: THREE.Object3D;
  /** 左後活動部件（四足坐騎用）。 */
  leftB?: THREE.Object3D;
  /** 右後活動部件（四足坐騎用）。 */
  rightB?: THREE.Object3D;
}

/** 單一 3D 角色骨架參考，供場景更新走路擺動、坐騎動畫與面向。 */
export interface AvatarRig {
  /** 角色根群組（位置對應格子中心）。 */
  root: THREE.Group;
  /** 整體旋轉群組（控制面向，包含角色與坐騎）。 */
  bodyGroup: THREE.Group;
  /** 角色人物本體群組（騎乘時可上下起伏與調整高度）。 */
  riderGroup: THREE.Group;
  /** 左腿（走路擺動用）。 */
  leftLeg: THREE.Object3D;
  /** 右腿（走路擺動用）。 */
  rightLeg: THREE.Object3D;
  /** 左臂（走路擺動用）。 */
  leftArm: THREE.Object3D;
  /** 右臂（走路擺動用）。 */
  rightArm: THREE.Object3D;
  /** 坐騎移動模式：walk 步行、stand 站立滑行、sit 坐姿騎乘、float 浮空懸浮。 */
  mountMode: 'walk' | 'stand' | 'sit' | 'float';
  /** 角色人物基準高度偏移（供浮空起伏時回復）。 */
  riderOffsetY: number;
  /** 頭頂名牌建議高度。 */
  labelHeight: number;
  /** 坐騎根群組（浮空類坐騎一起上下起伏）。 */
  mountGroup?: THREE.Group;
  /** 坐騎基準高度。 */
  mountOffsetY: number;
  /** 坐騎可動部件（奔跑四肢或拍動雙翼）。 */
  mountAnim?: MountAnimParts;
}

/** 面向轉換為 Three.js Y 軸旋轉弧度（+Z 為南／down，-Z 為北／up，+X 為東／right，-X 為西／left）。 */
export function facingToYaw(facing: Facing): number {
  switch (facing) {
    case 'down': return 0;
    case 'up': return Math.PI;
    case 'right': return Math.PI / 2;
    case 'left': return -Math.PI / 2;
  }
}

/** 集中追蹤並快取同一個辦公室場景內共用的幾何、材質與紋理，避免重複建立與 GPU 記憶體外洩。 */
export class OfficeAssetKit {
  private readonly geometries = new Map<string, THREE.BufferGeometry>();
  private readonly materials = new Map<string, THREE.Material>();
  private readonly textures: THREE.Texture[] = [];

  /** 取得或建立可共用的盒狀幾何。 */
  box(w: number, h: number, d: number): THREE.BoxGeometry {
    const key = `box:${w}:${h}:${d}`;
    let geo = this.geometries.get(key) as THREE.BoxGeometry | undefined;
    if (!geo) {
      geo = new THREE.BoxGeometry(w, h, d);
      this.geometries.set(key, geo);
    }
    return geo;
  }

  /** 取得或建立可共用的圓柱幾何。 */
  cylinder(rt: number, rb: number, h: number, segments = 10): THREE.CylinderGeometry {
    const key = `cyl:${rt}:${rb}:${h}:${segments}`;
    let geo = this.geometries.get(key) as THREE.CylinderGeometry | undefined;
    if (!geo) {
      geo = new THREE.CylinderGeometry(rt, rb, h, segments);
      this.geometries.set(key, geo);
    }
    return geo;
  }

  /** 取得或建立可共用的球體幾何。 */
  sphere(r: number, segments = 10): THREE.SphereGeometry {
    const key = `sph:${r}:${segments}`;
    let geo = this.geometries.get(key) as THREE.SphereGeometry | undefined;
    if (!geo) {
      geo = new THREE.SphereGeometry(r, segments, Math.max(6, Math.floor(segments * 0.8)));
      this.geometries.set(key, geo);
    }
    return geo;
  }

  /** 取得或建立標準 PBR 材質。 */
  mat(color: number, options: { roughness?: number; metalness?: number; emissive?: number; emissiveIntensity?: number; transparent?: boolean; opacity?: number } = {}): THREE.MeshStandardMaterial {
    const r = options.roughness ?? 0.78;
    const m = options.metalness ?? 0.06;
    const e = options.emissive ?? 0x000000;
    const ei = options.emissiveIntensity ?? 0;
    const tr = options.transparent ?? false;
    const op = options.opacity ?? 1;
    const key = `std:${color}:${r}:${m}:${e}:${ei}:${tr}:${op}`;
    let material = this.materials.get(key) as THREE.MeshStandardMaterial | undefined;
    if (!material) {
      material = new THREE.MeshStandardMaterial({
        color,
        roughness: r,
        metalness: m,
        emissive: e,
        emissiveIntensity: ei,
        transparent: tr,
        opacity: op,
      });
      this.materials.set(key, material);
    }
    return material;
  }

  /** 登記並回傳自訂材質，供 dispose 一併釋放。 */
  trackMaterial<T extends THREE.Material>(key: string, material: T): T {
    this.materials.set(key, material);
    return material;
  }

  /** 登記紋理，供 dispose 一併釋放。 */
  trackTexture<T extends THREE.Texture>(texture: T): T {
    this.textures.push(texture);
    return texture;
  }

  /** 釋放所有已建立的幾何、材質與紋理。 */
  dispose(): void {
    this.geometries.forEach((geo) => geo.dispose());
    this.materials.forEach((mat) => mat.dispose());
    this.textures.forEach((tex) => tex.dispose());
    this.geometries.clear();
    this.materials.clear();
    this.textures.length = 0;
  }
}

function addPart(
  parent: THREE.Object3D,
  geo: THREE.BufferGeometry,
  mat: THREE.Material,
  x: number,
  y: number,
  z: number,
  castShadow = true,
  receiveShadow = true,
): THREE.Mesh {
  const mesh = new THREE.Mesh(geo, mat);
  mesh.position.set(x, y, z);
  mesh.castShadow = castShadow;
  mesh.receiveShadow = receiveShadow;
  parent.add(mesh);
  return mesh;
}

/**
 * 以 InstancedMesh 建立整間辦公室的地板、外牆（南側／東側採低矮剖面牆避免遮擋視線）與室內玻璃隔間牆。
 * @param map 後端產生的辦公室地圖。
 * @param kit 共用幾何與材質池。
 * @returns 包含地板與牆體的群組，以及供 Raycaster 點擊地面的不可見平面。
 */
export function buildFloorAndWalls(map: OfficeMap, kit: OfficeAssetKit): { group: THREE.Group; floorHitPlane: THREE.Mesh } {
  const palette = getOfficeThemePalette(map.theme);
  const group = new THREE.Group();
  const dummy = new THREE.Object3D();

  // 建築底板（略大於地圖一圈，讓 3D 模型有立體底座感）
  const basePlate = new THREE.Mesh(
    kit.box(map.width + 0.6, 0.24, map.height + 0.6),
    kit.mat(palette.wallCap, { roughness: 0.9 }),
  );
  basePlate.position.set(map.width / 2, -0.14, map.height / 2);
  basePlate.receiveShadow = true;
  group.add(basePlate);

  // 依區塊分類地板格，每種區塊僅佔 1 個 Draw Call
  const zoneBuckets: Record<'desk' | 'meeting' | 'pantry' | 'entrance', Array<{ x: number; y: number }>> = {
    desk: [],
    meeting: [],
    pantry: [],
    entrance: [],
  };
  const outerTallWalls: Array<{ x: number; y: number }> = [];
  const outerLowWalls: Array<{ x: number; y: number }> = [];
  const innerWalls: Array<{ x: number; y: number }> = [];

  for (let y = 0; y < map.height; y++) {
    for (let x = 0; x < map.width; x++) {
      if (map.grid[y][x] === '#') {
        const isNorthOrWest = y === 0 || x === 0;
        const isSouthOrEast = y === map.height - 1 || x === map.width - 1;
        if (isNorthOrWest && !isSouthOrEast) outerTallWalls.push({ x, y });
        else if (isNorthOrWest && isSouthOrEast) outerLowWalls.push({ x, y });
        else if (isSouthOrEast) outerLowWalls.push({ x, y });
        else innerWalls.push({ x, y });
      } else {
        const type = zoneAt(map, x, y)?.type ?? 'desk';
        zoneBuckets[type].push({ x, y });
      }
    }
  }

  const tileGeo = kit.box(0.996, 0.04, 0.996);
  for (const zoneType of ['desk', 'meeting', 'pantry', 'entrance'] as const) {
    const cells = zoneBuckets[zoneType];
    if (cells.length === 0) continue;
    const cfg = palette.floors[zoneType];
    const tex = kit.trackTexture(createFloorTileTexture(cfg.base, cfg.accent, cfg.pattern));
    const mat = kit.trackMaterial(`floor-mat:${map.theme}:${zoneType}`, new THREE.MeshStandardMaterial({ map: tex, roughness: cfg.pattern === 'metal' ? 0.55 : 0.85, metalness: cfg.pattern === 'metal' ? 0.25 : 0.04 }));
    const inst = new THREE.InstancedMesh(tileGeo, mat, cells.length);
    inst.receiveShadow = true;
    cells.forEach((cell, i) => {
      dummy.position.set(cell.x + 0.5, -0.02, cell.y + 0.5);
      dummy.rotation.set(0, 0, 0);
      dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      inst.setMatrixAt(i, dummy.matrix);
    });
    inst.instanceMatrix.needsUpdate = true;
    group.add(inst);
  }

  // 外牆（北牆、西牆）：完整高度 + 踢腳板 + 頂蓋壓條
  if (outerTallWalls.length > 0) {
    const bodyInst = new THREE.InstancedMesh(kit.box(1, 1.28, 1), kit.mat(palette.wallBody, { roughness: 0.85 }), outerTallWalls.length);
    const baseInst = new THREE.InstancedMesh(kit.box(1.02, 0.14, 1.02), kit.mat(palette.wallBaseboard, { roughness: 0.7 }), outerTallWalls.length);
    const capInst = new THREE.InstancedMesh(kit.box(1.02, 0.08, 1.02), kit.mat(palette.wallCap, { roughness: 0.65 }), outerTallWalls.length);
    bodyInst.castShadow = true;
    bodyInst.receiveShadow = true;
    capInst.castShadow = true;
    outerTallWalls.forEach((cell, i) => {
      dummy.rotation.set(0, 0, 0);
      dummy.scale.set(1, 1, 1);
      dummy.position.set(cell.x + 0.5, 0.64, cell.y + 0.5);
      dummy.updateMatrix();
      bodyInst.setMatrixAt(i, dummy.matrix);
      dummy.position.set(cell.x + 0.5, 0.07, cell.y + 0.5);
      dummy.updateMatrix();
      baseInst.setMatrixAt(i, dummy.matrix);
      dummy.position.set(cell.x + 0.5, 1.32, cell.y + 0.5);
      dummy.updateMatrix();
      capInst.setMatrixAt(i, dummy.matrix);
    });
    bodyInst.instanceMatrix.needsUpdate = true;
    baseInst.instanceMatrix.needsUpdate = true;
    capInst.instanceMatrix.needsUpdate = true;
    group.add(bodyInst, baseInst, capInst);
  }

  // 外牆（南牆、東牆）：低矮剖面牆（切面高度 0.30），讓 2.5D 斜俯視角能清楚看到所有內部區域
  if (outerLowWalls.length > 0) {
    const lowBody = new THREE.InstancedMesh(kit.box(1, 0.26, 1), kit.mat(palette.wallBody, { roughness: 0.85 }), outerLowWalls.length);
    const lowCap = new THREE.InstancedMesh(kit.box(1.02, 0.06, 1.02), kit.mat(palette.wallCap, { roughness: 0.65 }), outerLowWalls.length);
    lowBody.castShadow = true;
    lowBody.receiveShadow = true;
    outerLowWalls.forEach((cell, i) => {
      dummy.rotation.set(0, 0, 0);
      dummy.scale.set(1, 1, 1);
      dummy.position.set(cell.x + 0.5, 0.13, cell.y + 0.5);
      dummy.updateMatrix();
      lowBody.setMatrixAt(i, dummy.matrix);
      dummy.position.set(cell.x + 0.5, 0.29, cell.y + 0.5);
      dummy.updateMatrix();
      lowCap.setMatrixAt(i, dummy.matrix);
    });
    lowBody.instanceMatrix.needsUpdate = true;
    lowCap.instanceMatrix.needsUpdate = true;
    group.add(lowBody, lowCap);
  }

  // 室內隔間牆：現代半實牆 + 半透明霧面玻璃隔板 + 金屬框，保留通透空間感
  if (innerWalls.length > 0) {
    const lowerWall = new THREE.InstancedMesh(kit.box(0.98, 0.42, 0.98), kit.mat(palette.wallBody, { roughness: 0.82 }), innerWalls.length);
    const glassPanel = new THREE.InstancedMesh(
      kit.box(0.92, 0.66, 0.16),
      kit.mat(palette.glassTint, { roughness: 0.18, metalness: 0.12, transparent: true, opacity: 0.34 }),
      innerWalls.length,
    );
    const topRail = new THREE.InstancedMesh(kit.box(0.98, 0.07, 0.24), kit.mat(palette.glassFrame, { roughness: 0.5, metalness: 0.35 }), innerWalls.length);
    lowerWall.castShadow = true;
    lowerWall.receiveShadow = true;

    innerWalls.forEach((cell, i) => {
      // 判斷隔間方向：若上下有牆則玻璃沿南北向（旋轉 90°）
      const vertical = (cell.y > 0 && map.grid[cell.y - 1][cell.x] === '#') && (cell.y + 1 < map.height && map.grid[cell.y + 1][cell.x] === '#');
      const rotY = vertical ? Math.PI / 2 : 0;

      dummy.position.set(cell.x + 0.5, 0.21, cell.y + 0.5);
      dummy.rotation.set(0, 0, 0);
      dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      lowerWall.setMatrixAt(i, dummy.matrix);

      dummy.position.set(cell.x + 0.5, 0.75, cell.y + 0.5);
      dummy.rotation.set(0, rotY, 0);
      dummy.updateMatrix();
      glassPanel.setMatrixAt(i, dummy.matrix);

      dummy.position.set(cell.x + 0.5, 1.11, cell.y + 0.5);
      dummy.rotation.set(0, rotY, 0);
      dummy.updateMatrix();
      topRail.setMatrixAt(i, dummy.matrix);
    });
    lowerWall.instanceMatrix.needsUpdate = true;
    glassPanel.instanceMatrix.needsUpdate = true;
    topRail.instanceMatrix.needsUpdate = true;
    group.add(lowerWall, glassPanel, topRail);
  }

  // 專供滑鼠點擊地板尋路使用的不可見平面，單一雙三角形幾何確保 Raycast 效能極佳
  const hitGeo = kit.box(map.width, 0.01, map.height);
  const hitMat = kit.trackMaterial('floor-hit-invisible', new THREE.MeshBasicMaterial({ visible: false }));
  const floorHitPlane = new THREE.Mesh(hitGeo, hitMat);
  floorHitPlane.position.set(map.width / 2, 0.005, map.height / 2);
  group.add(floorHitPlane);

  return { group, floorHitPlane };
}

function buildDesk(kit: OfficeAssetKit, palette: OfficeThemePalette): THREE.Group {
  const g = new THREE.Group();
  const topMat = kit.mat(palette.deskTop, { roughness: 0.55 });
  const legMat = kit.mat(palette.deskLeg, { roughness: 0.5, metalness: 0.35 });
  const darkMat = kit.mat(0x1e293b, { roughness: 0.45, metalness: 0.2 });
  const screenMat = kit.mat(palette.screenGlow, { roughness: 0.2, emissive: palette.screenGlow, emissiveIntensity: 0.55 });

  // 桌面與四支細腳
  addPart(g, kit.box(0.96, 0.06, 0.86), topMat, 0, 0.56, 0);
  for (const [lx, lz] of [[-0.42, -0.36], [0.42, -0.36], [-0.42, 0.36], [0.42, 0.36]]) {
    addPart(g, kit.box(0.06, 0.54, 0.06), legMat, lx, 0.27, lz);
  }
  // 雙螢幕支架與發光寬螢幕（朝 +Z 方向面對椅子）
  addPart(g, kit.box(0.18, 0.04, 0.14), darkMat, 0, 0.61, -0.2);
  addPart(g, kit.box(0.06, 0.18, 0.05), darkMat, 0, 0.7, -0.22);
  addPart(g, kit.box(0.36, 0.24, 0.03), darkMat, -0.2, 0.78, -0.2);
  addPart(g, kit.box(0.32, 0.19, 0.015), screenMat, -0.2, 0.78, -0.18, false, false);
  addPart(g, kit.box(0.36, 0.24, 0.03), darkMat, 0.2, 0.78, -0.2);
  addPart(g, kit.box(0.32, 0.19, 0.015), screenMat, 0.2, 0.78, -0.18, false, false);
  // 鍵盤與滑鼠
  addPart(g, kit.box(0.36, 0.025, 0.14), darkMat, -0.05, 0.605, 0.12, false);
  addPart(g, kit.box(0.07, 0.025, 0.1), kit.mat(0x475569), 0.24, 0.605, 0.14, false);
  return g;
}

function buildDeskSide(kit: OfficeAssetKit, palette: OfficeThemePalette): THREE.Group {
  const g = new THREE.Group();
  const topMat = kit.mat(palette.deskTop, { roughness: 0.55 });
  const legMat = kit.mat(palette.deskLeg, { roughness: 0.5, metalness: 0.35 });
  addPart(g, kit.box(0.96, 0.06, 0.86), topMat, 0, 0.56, 0);
  for (const [lx, lz] of [[-0.42, -0.36], [0.42, -0.36], [-0.42, 0.36], [0.42, 0.36]]) {
    addPart(g, kit.box(0.06, 0.54, 0.06), legMat, lx, 0.27, lz);
  }
  // 文件夾
  addPart(g, kit.box(0.28, 0.03, 0.34), kit.mat(0x3b82f6), -0.2, 0.605, 0.04, false);
  addPart(g, kit.box(0.22, 0.035, 0.28), kit.mat(0xffffff), -0.2, 0.612, 0.04, false);
  // 紅色馬克杯
  addPart(g, kit.cylinder(0.055, 0.05, 0.11, 8), kit.mat(0xef4444), 0.2, 0.645, 0.14, false);
  // 小桌栽
  addPart(g, kit.cylinder(0.075, 0.06, 0.1, 8), kit.mat(0xd97706), 0.24, 0.64, -0.18, false);
  addPart(g, kit.sphere(0.085, 8), kit.mat(0x22c55e), 0.24, 0.72, -0.18, false);
  return g;
}

function buildChair(kit: OfficeAssetKit, palette: OfficeThemePalette): THREE.Group {
  const g = new THREE.Group();
  const frameMat = kit.mat(0x1e293b, { roughness: 0.45, metalness: 0.35 });
  const seatMat = kit.mat(palette.chairSeat, { roughness: 0.75 });
  // 底座與氣壓棒
  addPart(g, kit.cylinder(0.22, 0.24, 0.05, 8), frameMat, 0, 0.04, 0, false);
  addPart(g, kit.cylinder(0.04, 0.04, 0.28, 8), frameMat, 0, 0.18, 0, false);
  // 座墊、扶手與椅背（面對 +Z）
  addPart(g, kit.box(0.46, 0.07, 0.44), seatMat, 0, 0.34, 0);
  addPart(g, kit.box(0.44, 0.42, 0.07), seatMat, 0, 0.56, -0.2);
  addPart(g, kit.box(0.05, 0.16, 0.34), frameMat, -0.24, 0.44, -0.02, false);
  addPart(g, kit.box(0.05, 0.16, 0.34), frameMat, 0.24, 0.44, -0.02, false);
  return g;
}

function buildMeetingTable(kit: OfficeAssetKit, palette: OfficeThemePalette): THREE.Group {
  const g = new THREE.Group();
  const tableMat = kit.mat(palette.meetingTable, { roughness: 0.45, metalness: 0.08 });
  const legMat = kit.mat(0x1e293b, { roughness: 0.5, metalness: 0.35 });
  addPart(g, kit.box(0.99, 0.08, 0.99), tableMat, 0, 0.58, 0);
  addPart(g, kit.box(0.18, 0.54, 0.18), legMat, 0, 0.27, 0);
  // 隨機感的桌上筆電與簡報筆記
  addPart(g, kit.box(0.28, 0.025, 0.2), kit.mat(0xcbd5e1, { metalness: 0.3 }), -0.18, 0.635, 0.1, false);
  addPart(g, kit.box(0.2, 0.02, 0.26), kit.mat(0xfef3c7), 0.22, 0.632, -0.12, false);
  return g;
}

function buildCoffeeStation(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  addPart(g, kit.box(0.96, 0.64, 0.82), kit.mat(0x475569, { roughness: 0.7 }), 0, 0.32, 0);
  addPart(g, kit.box(0.98, 0.06, 0.86), kit.mat(0xe2e8f0, { roughness: 0.35 }), 0, 0.66, 0);
  // 義式咖啡機
  addPart(g, kit.box(0.46, 0.4, 0.36), kit.mat(0x1e293b, { metalness: 0.4, roughness: 0.35 }), -0.14, 0.89, -0.06);
  addPart(g, kit.box(0.42, 0.1, 0.37), kit.mat(0xdc2626, { roughness: 0.4 }), -0.14, 1.02, -0.06, false);
  addPart(g, kit.cylinder(0.05, 0.04, 0.09, 8), kit.mat(0xffffff), -0.22, 0.74, 0.16, false);
  addPart(g, kit.cylinder(0.05, 0.04, 0.09, 8), kit.mat(0xffffff), -0.04, 0.74, 0.16, false);
  // 磨豆機
  addPart(g, kit.cylinder(0.09, 0.1, 0.32, 8), kit.mat(0x334155), 0.28, 0.85, -0.08);
  addPart(g, kit.cylinder(0.1, 0.06, 0.14, 8), kit.mat(0x92400e, { transparent: true, opacity: 0.85 }), 0.28, 1.06, -0.08, false);
  return g;
}

function buildFridge(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  const bodyMat = kit.mat(0xdce4ee, { roughness: 0.3, metalness: 0.45 });
  const trimMat = kit.mat(0x64748b, { roughness: 0.4, metalness: 0.5 });
  addPart(g, kit.box(0.84, 1.32, 0.76), bodyMat, 0, 0.66, 0);
  // 雙門分線與門把
  addPart(g, kit.box(0.02, 1.28, 0.02), trimMat, 0, 0.66, 0.38, false);
  addPart(g, kit.box(0.03, 0.34, 0.04), trimMat, -0.06, 0.86, 0.4, false);
  addPart(g, kit.box(0.03, 0.34, 0.04), trimMat, 0.06, 0.86, 0.4, false);
  // 製冰面板
  addPart(g, kit.box(0.18, 0.24, 0.03), kit.mat(0x1e293b), -0.22, 0.88, 0.38, false);
  return g;
}

function buildCounter(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  addPart(g, kit.box(0.98, 0.64, 0.82), kit.mat(0x64748b, { roughness: 0.7 }), 0, 0.32, 0);
  addPart(g, kit.box(1.0, 0.06, 0.86), kit.mat(0xf8fafc, { roughness: 0.35 }), 0, 0.66, 0);
  // 不鏽鋼水槽與水龍頭
  addPart(g, kit.box(0.52, 0.04, 0.4), kit.mat(0x475569, { metalness: 0.5, roughness: 0.3 }), 0, 0.68, 0.02, false);
  addPart(g, kit.cylinder(0.025, 0.025, 0.22, 8), kit.mat(0x94a3b8, { metalness: 0.6, roughness: 0.25 }), 0, 0.78, -0.22, false);
  addPart(g, kit.box(0.05, 0.04, 0.14), kit.mat(0x94a3b8, { metalness: 0.6, roughness: 0.25 }), 0, 0.88, -0.15, false);
  return g;
}

function buildWaterCooler(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  addPart(g, kit.box(0.46, 0.76, 0.46), kit.mat(0xf8fafc, { roughness: 0.45 }), 0, 0.38, 0);
  addPart(g, kit.box(0.32, 0.18, 0.04), kit.mat(0x1e293b), 0, 0.56, 0.22, false);
  addPart(g, kit.box(0.05, 0.05, 0.05), kit.mat(0xef4444), -0.07, 0.58, 0.24, false);
  addPart(g, kit.box(0.05, 0.05, 0.05), kit.mat(0x3b82f6), 0.07, 0.58, 0.24, false);
  // 透明水桶
  addPart(g, kit.cylinder(0.18, 0.18, 0.42, 10), kit.mat(0x38bdf8, { roughness: 0.15, transparent: true, opacity: 0.68 }), 0, 0.97, 0);
  return g;
}

function buildRoundTable(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  addPart(g, kit.cylinder(0.24, 0.28, 0.05, 10), kit.mat(0x334155, { metalness: 0.35 }), 0, 0.025, 0, false);
  addPart(g, kit.cylinder(0.06, 0.06, 0.52, 8), kit.mat(0x475569, { metalness: 0.35 }), 0, 0.28, 0);
  addPart(g, kit.cylinder(0.44, 0.44, 0.06, 14), kit.mat(0xd97706, { roughness: 0.5 }), 0, 0.56, 0);
  addPart(g, kit.cylinder(0.05, 0.04, 0.08, 8), kit.mat(0xffffff), -0.14, 0.63, 0.08, false);
  addPart(g, kit.cylinder(0.06, 0.05, 0.1, 8), kit.mat(0x10b981), 0.14, 0.64, -0.08, false);
  return g;
}

function buildSofa(kit: OfficeAssetKit, palette: OfficeThemePalette): THREE.Group {
  const g = new THREE.Group();
  const fabric = kit.mat(palette.sofaFabric, { roughness: 0.88 });
  const cushion = kit.mat(0xf59e0b, { roughness: 0.85 });
  const leg = kit.mat(0x78350f, { roughness: 0.6 });
  // 底座與木腳
  addPart(g, kit.box(0.92, 0.24, 0.72), fabric, 0, 0.22, 0.04);
  for (const [lx, lz] of [[-0.4, -0.26], [0.4, -0.26], [-0.4, 0.32], [0.4, 0.32]]) {
    addPart(g, kit.box(0.07, 0.1, 0.07), leg, lx, 0.05, lz, false);
  }
  // 靠背與兩側扶手
  addPart(g, kit.box(0.92, 0.46, 0.18), fabric, 0, 0.48, -0.26);
  addPart(g, kit.box(0.14, 0.34, 0.74), fabric, -0.4, 0.38, 0.02);
  addPart(g, kit.box(0.14, 0.34, 0.74), fabric, 0.4, 0.38, 0.02);
  // 亮色抱枕
  addPart(g, kit.box(0.22, 0.2, 0.12), cushion, -0.22, 0.44, -0.12, false);
  addPart(g, kit.box(0.22, 0.2, 0.12), kit.mat(0xfbbf24, { roughness: 0.85 }), 0.22, 0.44, -0.12, false);
  return g;
}

function buildBookshelf(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  const wood = kit.mat(0x78350f, { roughness: 0.65 });
  addPart(g, kit.box(0.92, 1.24, 0.42), wood, 0, 0.62, -0.18);
  // 彩色書本群組
  const bookColors = [0xef4444, 0x3b82f6, 0x10b981, 0xf59e0b, 0x8b5cf6, 0xec4899];
  for (let row = 0; row < 3; row++) {
    const baseY = 0.22 + row * 0.36;
    for (let i = 0; i < 4; i++) {
      addPart(g, kit.box(0.16, 0.24, 0.3), kit.mat(bookColors[(row * 3 + i) % bookColors.length]), -0.28 + i * 0.19, baseY, -0.1, false);
    }
  }
  return g;
}

function buildPlant(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  // 陶瓷花盆與土壤
  addPart(g, kit.cylinder(0.24, 0.18, 0.34, 10), kit.mat(0xf8fafc, { roughness: 0.4 }), 0, 0.17, 0);
  addPart(g, kit.cylinder(0.21, 0.21, 0.04, 10), kit.mat(0x5c3a21), 0, 0.33, 0, false);
  // 層次感觀葉植物樹冠
  addPart(g, kit.cylinder(0.04, 0.05, 0.28, 6), kit.mat(0x4d7c0f), 0, 0.46, 0, false);
  addPart(g, kit.sphere(0.26, 8), kit.mat(0x16a34a, { roughness: 0.75 }), 0, 0.72, 0);
  addPart(g, kit.sphere(0.2, 8), kit.mat(0x22c55e, { roughness: 0.75 }), -0.15, 0.64, 0.12);
  addPart(g, kit.sphere(0.19, 8), kit.mat(0x15803d, { roughness: 0.75 }), 0.15, 0.66, -0.1);
  addPart(g, kit.sphere(0.16, 8), kit.mat(0x4ade80, { roughness: 0.75 }), 0.06, 0.88, 0.05);
  return g;
}

function buildWhiteboard(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  // 掛在北牆面向南側（z = +0.52 貼於牆面）
  addPart(g, kit.box(0.96, 0.64, 0.06), kit.mat(0x334155), 0, 0.78, 0.51, false);
  addPart(g, kit.box(0.88, 0.56, 0.02), kit.mat(0xffffff, { roughness: 0.3 }), 0, 0.78, 0.54, false, false);
  // 長條圖與便利貼細節
  addPart(g, kit.box(0.1, 0.16, 0.01), kit.mat(0x3b82f6), -0.26, 0.66, 0.555, false, false);
  addPart(g, kit.box(0.1, 0.26, 0.01), kit.mat(0x10b981), -0.12, 0.71, 0.555, false, false);
  addPart(g, kit.box(0.1, 0.32, 0.01), kit.mat(0xf59e0b), 0.02, 0.74, 0.555, false, false);
  addPart(g, kit.box(0.14, 0.14, 0.01), kit.mat(0xfef08a), 0.24, 0.84, 0.555, false, false);
  addPart(g, kit.box(0.14, 0.14, 0.01), kit.mat(0xfda4af), 0.24, 0.66, 0.555, false, false);
  return g;
}

function buildRug(kit: OfficeAssetKit, palette: OfficeThemePalette): THREE.Group {
  const g = new THREE.Group();
  addPart(g, kit.box(0.96, 0.02, 0.96), kit.mat(palette.rugBorder, { roughness: 0.95 }), 0, 0.01, 0, false, true);
  addPart(g, kit.box(0.8, 0.024, 0.8), kit.mat(palette.rugColor, { roughness: 0.95 }), 0, 0.012, 0, false, true);
  return g;
}

function buildCabinet(kit: OfficeAssetKit): THREE.Group {
  const g = new THREE.Group();
  addPart(g, kit.box(0.76, 0.58, 0.64), kit.mat(0xcbd5e1, { roughness: 0.55 }), 0, 0.29, 0);
  addPart(g, kit.box(0.46, 0.03, 0.04), kit.mat(0x475569), 0, 0.4, 0.32, false);
  addPart(g, kit.box(0.46, 0.03, 0.04), kit.mat(0x475569), 0, 0.18, 0.32, false);
  // 事務雷射印表機
  addPart(g, kit.box(0.56, 0.26, 0.46), kit.mat(0x334155, { roughness: 0.45 }), 0, 0.71, 0);
  addPart(g, kit.box(0.36, 0.04, 0.28), kit.mat(0xffffff), 0, 0.85, -0.02, false);
  return g;
}

function inferOrientation(item: OfficeFurniture, map: OfficeMap, seatByPos: Map<string, OfficeSeat>, furnitureByPos: Map<string, string>): number {
  const key = `${item.x},${item.y}`;
  if (item.kind === 'chair') {
    const seat = seatByPos.get(key);
    if (seat) return facingToYaw(seat.facing);
    if (furnitureByPos.get(`${item.x},${item.y + 1}`) === 'meeting-table') return 0;
    if (furnitureByPos.get(`${item.x},${item.y - 1}`) === 'meeting-table') return Math.PI;
    return 0;
  }
  if (item.kind === 'desk' || item.kind === 'desk-side') {
    // 若北側（y-1）是通道／座位，桌面面向北側讓螢幕朝向坐著的人；否則面向南側
    const northWalkable = item.y > 0 && map.grid[item.y - 1][item.x] === '.';
    return northWalkable ? Math.PI : 0;
  }
  if (item.kind === 'sofa') {
    if (furnitureByPos.get(`${item.x},${item.y + 1}`) === 'table') return 0;
    if (furnitureByPos.get(`${item.x + 1},${item.y}`) === 'table') return Math.PI / 2;
    if (furnitureByPos.get(`${item.x - 1},${item.y}`) === 'table') return -Math.PI / 2;
    return 0;
  }
  return 0;
}

/**
 * 依地圖家具清單建立所有 Low-Poly 3D 家具群組，並自動依周圍座位與桌位調整面向。
 * @param map 後端產生的辦公室地圖。
 * @param kit 共用幾何與材質池。
 * @returns 家具根群組。
 */
export function buildFurniture(map: OfficeMap, kit: OfficeAssetKit): THREE.Group {
  const palette = getOfficeThemePalette(map.theme);
  const group = new THREE.Group();
  const seatByPos = new Map(map.seats.map((seat) => [`${seat.x},${seat.y}`, seat]));
  const furnitureByPos = new Map(map.furniture.map((item) => [`${item.x},${item.y}`, item.kind]));

  for (const item of map.furniture) {
    let model: THREE.Group;
    switch (item.kind) {
      case 'desk': model = buildDesk(kit, palette); break;
      case 'desk-side': model = buildDeskSide(kit, palette); break;
      case 'chair': model = buildChair(kit, palette); break;
      case 'meeting-table': model = buildMeetingTable(kit, palette); break;
      case 'coffee': model = buildCoffeeStation(kit); break;
      case 'fridge': model = buildFridge(kit); break;
      case 'counter': model = buildCounter(kit); break;
      case 'water': model = buildWaterCooler(kit); break;
      case 'table': model = buildRoundTable(kit); break;
      case 'sofa': model = buildSofa(kit, palette); break;
      case 'bookshelf': model = buildBookshelf(kit); break;
      case 'plant': model = buildPlant(kit); break;
      case 'whiteboard': model = buildWhiteboard(kit); break;
      case 'rug': model = buildRug(kit, palette); break;
      case 'cabinet': model = buildCabinet(kit); break;
      default: model = buildRoundTable(kit); break;
    }
    model.position.set(item.x + 0.5, 0, item.y + 0.5);
    model.rotation.y = inferOrientation(item, map, seatByPos, furnitureByPos);
    group.add(model);
  }
  return group;
}

function attachHandProp(prop: AvatarPropKey, leftArm: THREE.Group, rightArm: THREE.Group, kit: OfficeAssetKit): void {
  if (!prop) return;
  const g = new THREE.Group();

  if (prop === 'coffee') {
    // 外帶咖啡杯（白色杯身 + 隔熱紙套 + 白色杯蓋）
    addPart(g, kit.cylinder(0.052, 0.04, 0.14, 8), kit.mat(0xffffff), 0, 0.04, 0.08, false);
    addPart(g, kit.cylinder(0.05, 0.046, 0.06, 8), kit.mat(0xb45309), 0, 0.04, 0.08, false);
    addPart(g, kit.cylinder(0.056, 0.054, 0.025, 8), kit.mat(0xf8fafc), 0, 0.12, 0.08, false);
    g.position.set(0, -0.22, 0.02);
    rightArm.add(g);
    rightArm.rotation.x = -0.55;
    return;
  }

  if (prop === 'laptop') {
    // 隨身銀色筆電（微開機身 + 發光螢幕）
    addPart(g, kit.box(0.24, 0.02, 0.16), kit.mat(0xcbd5e1, { metalness: 0.45, roughness: 0.3 }), 0, 0, 0.12, false);
    const screen = addPart(g, kit.box(0.24, 0.15, 0.018), kit.mat(0x94a3b8, { metalness: 0.45, roughness: 0.3 }), 0, 0.075, 0.045, false);
    screen.rotation.x = -0.25;
    const glow = addPart(g, kit.box(0.21, 0.12, 0.01), kit.mat(0x38bdf8, { emissive: 0x38bdf8, emissiveIntensity: 0.7 }), 0, 0.075, 0.056, false, false);
    glow.rotation.x = -0.25;
    g.position.set(-0.04, -0.2, 0.06);
    rightArm.add(g);
    rightArm.rotation.x = -0.65;
    return;
  }

  if (prop === 'sword') {
    // 勇者騎士劍（握柄 + 金色十字護手 + 銀白劍身）
    addPart(g, kit.cylinder(0.024, 0.024, 0.16, 6), kit.mat(0x78350f), 0, 0, 0, false);
    addPart(g, kit.sphere(0.036, 6), kit.mat(0xf59e0b, { metalness: 0.55, roughness: 0.3 }), 0, -0.09, 0, false);
    addPart(g, kit.box(0.18, 0.04, 0.05), kit.mat(0xf59e0b, { metalness: 0.55, roughness: 0.3 }), 0, 0.09, 0);
    addPart(g, kit.box(0.055, 0.52, 0.02), kit.mat(0xe2e8f0, { metalness: 0.75, roughness: 0.2 }), 0, 0.37, 0);
    g.position.set(0.02, -0.24, 0.08);
    g.rotation.x = Math.PI * 0.34;
    rightArm.add(g);
    return;
  }

  if (prop === 'saber') {
    // 星際光劍（金屬劍柄 + 發光青藍光刃）
    addPart(g, kit.cylinder(0.026, 0.028, 0.18, 8), kit.mat(0x334155, { metalness: 0.7, roughness: 0.25 }), 0, 0, 0, false);
    addPart(g, kit.cylinder(0.034, 0.034, 0.04, 8), kit.mat(0x94a3b8, { metalness: 0.8, roughness: 0.2 }), 0, 0.08, 0, false);
    addPart(g, kit.cylinder(0.022, 0.022, 0.58, 8), kit.mat(0x38bdf8, { emissive: 0x0ea5e9, emissiveIntensity: 1.4, roughness: 0.1 }), 0, 0.39, 0, false, false);
    g.position.set(0.02, -0.24, 0.08);
    g.rotation.x = Math.PI * 0.32;
    rightArm.add(g);
    return;
  }

  if (prop === 'wand') {
    // 魔法法杖（胡桃木杖身 + 金戒 + 發光紫水晶）
    addPart(g, kit.cylinder(0.022, 0.028, 0.72, 6), kit.mat(0x78350f, { roughness: 0.7 }), 0, 0.24, 0);
    addPart(g, kit.cylinder(0.04, 0.03, 0.05, 6), kit.mat(0xfbbf24, { metalness: 0.6, roughness: 0.3 }), 0, 0.61, 0, false);
    const gem = addPart(g, kit.box(0.09, 0.09, 0.09), kit.mat(0xd8b4fe, { emissive: 0xa855f7, emissiveIntensity: 1.2, roughness: 0.15 }), 0, 0.69, 0, false, false);
    gem.rotation.set(Math.PI / 4, Math.PI / 4, 0);
    g.position.set(0.03, -0.24, 0.06);
    g.rotation.x = Math.PI * 0.18;
    rightArm.add(g);
    return;
  }

  if (prop === 'shield') {
    // 皇家藍金盾牌（裝在左手臂外側）
    addPart(g, kit.box(0.05, 0.36, 0.3), kit.mat(0x1d4ed8, { metalness: 0.3, roughness: 0.4 }), -0.08, -0.14, 0.04);
    addPart(g, kit.box(0.06, 0.32, 0.05), kit.mat(0xfbbf24, { metalness: 0.55, roughness: 0.3 }), -0.085, -0.14, 0.04, false);
    addPart(g, kit.box(0.06, 0.05, 0.26), kit.mat(0xfbbf24, { metalness: 0.55, roughness: 0.3 }), -0.085, -0.14, 0.04, false);
    leftArm.add(g);
  }
}

function buildMount(mount: AvatarMountKey, kit: OfficeAssetKit): {
  mountGroup?: THREE.Group;
  mode: AvatarRig['mountMode'];
  riderOffsetY: number;
  mountOffsetY: number;
  labelHeight: number;
  anim?: MountAnimParts;
} {
  if (!mount) {
    return { mode: 'walk', riderOffsetY: 0, mountOffsetY: 0, labelHeight: 1.34 };
  }

  const g = new THREE.Group();

  if (mount === 'chair') {
    // 滑輪辦公椅坐騎
    const frameMat = kit.mat(0x1e293b, { metalness: 0.35, roughness: 0.45 });
    const seatMat = kit.mat(0x0284c7, { roughness: 0.72 });
    addPart(g, kit.cylinder(0.24, 0.26, 0.05, 8), frameMat, 0, 0.05, 0, false);
    addPart(g, kit.cylinder(0.04, 0.04, 0.22, 8), frameMat, 0, 0.16, 0, false);
    addPart(g, kit.box(0.44, 0.07, 0.42), seatMat, 0, 0.29, 0);
    addPart(g, kit.box(0.42, 0.4, 0.07), seatMat, 0, 0.5, -0.18);
    addPart(g, kit.box(0.05, 0.14, 0.32), frameMat, -0.22, 0.38, -0.02, false);
    addPart(g, kit.box(0.05, 0.14, 0.32), frameMat, 0.22, 0.38, -0.02, false);
    return { mountGroup: g, mode: 'sit', riderOffsetY: 0.1, mountOffsetY: 0, labelHeight: 1.46 };
  }

  if (mount === 'skate') {
    // 街頭彩色滑板
    addPart(g, kit.box(0.32, 0.045, 0.74), kit.mat(0xf97316, { roughness: 0.55 }), 0, 0.11, 0);
    addPart(g, kit.box(0.26, 0.05, 0.56), kit.mat(0x1e293b, { roughness: 0.85 }), 0, 0.115, 0, false);
    const wheelMat = kit.mat(0x38bdf8, { roughness: 0.4 });
    for (const [wx, wz] of [[-0.14, -0.22], [0.14, -0.22], [-0.14, 0.22], [0.14, 0.22]]) {
      const wheel = addPart(g, kit.cylinder(0.045, 0.045, 0.05, 8), wheelMat, wx, 0.05, wz, false);
      wheel.rotation.z = Math.PI / 2;
    }
    return { mountGroup: g, mode: 'stand', riderOffsetY: 0.14, mountOffsetY: 0, labelHeight: 1.48 };
  }

  if (mount === 'hover') {
    // 科幻浮空滑板（發光藍光推進條）
    addPart(g, kit.box(0.38, 0.06, 0.78), kit.mat(0x334155, { metalness: 0.65, roughness: 0.25 }), 0, 0.24, 0);
    addPart(g, kit.box(0.42, 0.025, 0.62), kit.mat(0x38bdf8, { emissive: 0x0ea5e9, emissiveIntensity: 1.2 }), 0, 0.22, 0, false, false);
    addPart(g, kit.cylinder(0.11, 0.14, 0.03, 10), kit.mat(0x38bdf8, { emissive: 0x38bdf8, emissiveIntensity: 1.1, transparent: true, opacity: 0.65 }), 0, 0.18, 0.2, false, false);
    addPart(g, kit.cylinder(0.11, 0.14, 0.03, 10), kit.mat(0x38bdf8, { emissive: 0x38bdf8, emissiveIntensity: 1.1, transparent: true, opacity: 0.65 }), 0, 0.18, -0.2, false, false);
    return { mountGroup: g, mode: 'float', riderOffsetY: 0.27, mountOffsetY: 0, labelHeight: 1.62 };
  }

  if (mount === 'cloud') {
    // 蓬鬆發光筋斗雲
    const cloudMat = kit.mat(0xfffbeb, { emissive: 0xfef3c7, emissiveIntensity: 0.35, roughness: 0.9 });
    addPart(g, kit.sphere(0.24, 9), cloudMat, 0, 0.24, 0);
    addPart(g, kit.sphere(0.19, 8), cloudMat, -0.2, 0.22, 0.06);
    addPart(g, kit.sphere(0.19, 8), cloudMat, 0.2, 0.22, -0.04);
    addPart(g, kit.sphere(0.17, 8), cloudMat, 0.04, 0.21, 0.2);
    addPart(g, kit.sphere(0.16, 8), cloudMat, -0.06, 0.21, -0.2);
    return { mountGroup: g, mode: 'float', riderOffsetY: 0.34, mountOffsetY: 0, labelHeight: 1.7 };
  }

  if (mount === 'corgi') {
    // 可愛短腿柯基犬坐騎（橘棕背 + 白胸白爪 + 尖耳 + 鞍座）
    const coat = kit.mat(0xd97706, { roughness: 0.8 });
    const white = kit.mat(0xfefce8, { roughness: 0.82 });
    const dark = kit.mat(0x1f2937, { roughness: 0.3 });
    const saddle = kit.mat(0xdc2626, { roughness: 0.65 });

    // 身體、白肚與紅鞍
    addPart(g, kit.box(0.4, 0.26, 0.68), coat, 0, 0.3, 0);
    addPart(g, kit.box(0.34, 0.12, 0.56), white, 0, 0.19, 0.04, false);
    addPart(g, kit.box(0.42, 0.05, 0.26), saddle, 0, 0.44, -0.02, false);
    // 頭、吻部、尖耳與小尾巴
    addPart(g, kit.box(0.32, 0.28, 0.28), coat, 0, 0.48, 0.38);
    addPart(g, kit.box(0.18, 0.13, 0.14), white, 0, 0.42, 0.53, false);
    addPart(g, kit.box(0.06, 0.05, 0.04), dark, 0, 0.46, 0.6, false);
    addPart(g, kit.box(0.04, 0.045, 0.02), dark, -0.08, 0.52, 0.525, false, false);
    addPart(g, kit.box(0.04, 0.045, 0.02), dark, 0.08, 0.52, 0.525, false, false);
    addPart(g, kit.box(0.08, 0.14, 0.06), coat, -0.12, 0.66, 0.34);
    addPart(g, kit.box(0.08, 0.14, 0.06), coat, 0.12, 0.66, 0.34);
    addPart(g, kit.sphere(0.08, 7), white, 0, 0.34, -0.36, false);

    // 四條短腿（走路時快速小跑步）
    const makeLeg = (lx: number, lz: number) => {
      const leg = new THREE.Group();
      leg.position.set(lx, 0.2, lz);
      addPart(leg, kit.box(0.09, 0.18, 0.09), white, 0, -0.09, 0);
      g.add(leg);
      return leg;
    };
    const leftA = makeLeg(-0.13, 0.22);
    const rightA = makeLeg(0.13, 0.22);
    const leftB = makeLeg(-0.13, -0.22);
    const rightB = makeLeg(0.13, -0.22);

    return {
      mountGroup: g,
      mode: 'sit',
      riderOffsetY: 0.24,
      mountOffsetY: 0,
      labelHeight: 1.58,
      anim: { kind: 'legs', leftA, rightA, leftB, rightB },
    };
  }

  // dragon：迷你翠綠飛龍坐騎（移動時雙翼拍動並略微懸浮）
  const scale = kit.mat(0x10b981, { roughness: 0.55 });
  const belly = kit.mat(0xfde68a, { roughness: 0.7 });
  const wingMat = kit.mat(0x059669, { roughness: 0.65 });
  const hornMat = kit.mat(0xf59e0b, { roughness: 0.4 });
  const eyeMat = kit.mat(0xfef08a, { emissive: 0xfacc15, emissiveIntensity: 0.9 });

  addPart(g, kit.box(0.4, 0.28, 0.66), scale, 0, 0.34, 0);
  addPart(g, kit.box(0.32, 0.1, 0.52), belly, 0, 0.22, 0.02, false);
  // 頸部、龍頭、雙角與眼睛
  addPart(g, kit.box(0.22, 0.22, 0.2), scale, 0, 0.5, 0.32);
  addPart(g, kit.box(0.26, 0.22, 0.32), scale, 0, 0.62, 0.44);
  addPart(g, kit.box(0.05, 0.14, 0.05), hornMat, -0.09, 0.76, 0.36, false);
  addPart(g, kit.box(0.05, 0.14, 0.05), hornMat, 0.09, 0.76, 0.36, false);
  addPart(g, kit.box(0.04, 0.04, 0.03), eyeMat, -0.135, 0.65, 0.5, false, false);
  addPart(g, kit.box(0.04, 0.04, 0.03), eyeMat, 0.135, 0.65, 0.5, false, false);
  // 龍尾與小爪
  addPart(g, kit.box(0.14, 0.12, 0.34), scale, 0, 0.32, -0.44);
  addPart(g, kit.box(0.08, 0.08, 0.22), hornMat, 0, 0.35, -0.66, false);
  for (const [lx, lz] of [[-0.15, 0.2], [0.15, 0.2], [-0.15, -0.2], [0.15, -0.2]]) {
    addPart(g, kit.box(0.09, 0.16, 0.09), scale, lx, 0.14, lz, false);
  }
  // 左右可動龍翼（支點在背部兩側）
  const leftWing = new THREE.Group();
  leftWing.position.set(-0.2, 0.44, 0);
  addPart(leftWing, kit.box(0.46, 0.04, 0.34), wingMat, -0.23, 0, -0.04);
  g.add(leftWing);

  const rightWing = new THREE.Group();
  rightWing.position.set(0.2, 0.44, 0);
  addPart(rightWing, kit.box(0.46, 0.04, 0.34), wingMat, 0.23, 0, -0.04);
  g.add(rightWing);

  return {
    mountGroup: g,
    mode: 'float',
    riderOffsetY: 0.3,
    mountOffsetY: 0.06,
    labelHeight: 1.72,
    anim: { kind: 'wings', leftA: leftWing, rightA: rightWing },
  };
}

/**
 * 建立 3D 低多邊形 Q 版角色模型（含基礎外觀、手持道具／武器與坐騎）。
 * @param avatarKey 角色外觀鍵（如 `a1` 或 `a1:sword:corgi`）。
 * @param kit 共用幾何與材質池。
 * @returns 含動畫關節與坐騎參考的 AvatarRig。
 */
export function createAvatarRig(avatarKey: string, kit: OfficeAssetKit): AvatarRig {
  const { base, prop, mount } = parseAvatarKey(avatarKey);
  const style = AVATAR_STYLES[base] ?? AVATAR_STYLES.a1;
  const root = new THREE.Group();
  const bodyGroup = new THREE.Group();
  const riderGroup = new THREE.Group();
  root.add(bodyGroup);
  bodyGroup.add(riderGroup);

  const shirtMat = kit.mat(style.shirt, { roughness: 0.72 });
  const pantsMat = kit.mat(style.pants, { roughness: 0.8 });
  const skinMat = kit.mat(style.skin, { roughness: 0.7 });
  const hairMat = kit.mat(style.hair, { roughness: 0.78 });
  const shoeMat = kit.mat(0x1f2937, { roughness: 0.65 });
  const eyeMat = kit.mat(0x111827, { roughness: 0.3 });

  // 腳底柔和光圈（幫助一眼辨認角色站在哪一格）
  addPart(root, kit.cylinder(0.3, 0.3, 0.015, 14), kit.mat(style.shirt, { transparent: true, opacity: 0.28, roughness: 0.9 }), 0, 0.01, 0, false, false);

  // 左右腿（支點在髖部，方便走路前後擺動或騎乘坐姿微抬）
  const leftLeg = new THREE.Group();
  leftLeg.position.set(-0.09, 0.32, 0);
  addPart(leftLeg, kit.box(0.11, 0.24, 0.12), pantsMat, 0, -0.12, 0);
  addPart(leftLeg, kit.box(0.12, 0.08, 0.16), shoeMat, 0, -0.27, 0.02);
  riderGroup.add(leftLeg);

  const rightLeg = new THREE.Group();
  rightLeg.position.set(0.09, 0.32, 0);
  addPart(rightLeg, kit.box(0.11, 0.24, 0.12), pantsMat, 0, -0.12, 0);
  addPart(rightLeg, kit.box(0.12, 0.08, 0.16), shoeMat, 0, -0.27, 0.02);
  riderGroup.add(rightLeg);

  // 軀幹與領口
  addPart(riderGroup, kit.box(0.32, 0.34, 0.2), shirtMat, 0, 0.5, 0);
  addPart(riderGroup, kit.box(0.16, 0.05, 0.21), kit.mat(0xffffff, { roughness: 0.6 }), 0, 0.65, 0.01, false);

  // 左右手臂（支點在肩膀）
  const leftArm = new THREE.Group();
  leftArm.position.set(-0.22, 0.62, 0);
  addPart(leftArm, kit.box(0.1, 0.24, 0.11), shirtMat, 0, -0.1, 0);
  addPart(leftArm, kit.sphere(0.05, 8), skinMat, 0, -0.24, 0, false);
  riderGroup.add(leftArm);

  const rightArm = new THREE.Group();
  rightArm.position.set(0.22, 0.62, 0);
  addPart(rightArm, kit.box(0.1, 0.24, 0.11), shirtMat, 0, -0.1, 0);
  addPart(rightArm, kit.sphere(0.05, 8), skinMat, 0, -0.24, 0, false);
  riderGroup.add(rightArm);

  // 頭部與眼睛（朝 +Z）
  addPart(riderGroup, kit.box(0.3, 0.28, 0.28), skinMat, 0, 0.84, 0);
  addPart(riderGroup, kit.box(0.04, 0.05, 0.02), eyeMat, -0.065, 0.85, 0.145, false, false);
  addPart(riderGroup, kit.box(0.04, 0.05, 0.02), eyeMat, 0.065, 0.85, 0.145, false, false);

  // 髮型變化
  addPart(riderGroup, kit.box(0.33, 0.1, 0.31), hairMat, 0, 0.99, -0.01);
  addPart(riderGroup, kit.box(0.32, 0.22, 0.08), hairMat, 0, 0.88, -0.13);
  if (style.hairStyle === 'bob') {
    addPart(riderGroup, kit.box(0.07, 0.22, 0.22), hairMat, -0.16, 0.84, -0.03, false);
    addPart(riderGroup, kit.box(0.07, 0.22, 0.22), hairMat, 0.16, 0.84, -0.03, false);
  } else if (style.hairStyle === 'bun') {
    addPart(riderGroup, kit.sphere(0.09, 8), hairMat, 0, 1.07, -0.06);
  } else if (style.hairStyle === 'spiky') {
    addPart(riderGroup, kit.box(0.1, 0.09, 0.1), hairMat, -0.08, 1.06, 0.04, false);
    addPart(riderGroup, kit.box(0.1, 0.11, 0.1), hairMat, 0.06, 1.07, 0.0, false);
  }

  // 掛載手持道具／武器，並記錄初始舉手角度供走路擺動時保留手持姿勢
  attachHandProp(prop, leftArm, rightArm, kit);
  rightArm.userData.baseX = rightArm.rotation.x;
  leftArm.userData.baseX = leftArm.rotation.x;

  // 掛載坐騎並調整人物站／坐姿高度
  const builtMount = buildMount(mount, kit);
  if (builtMount.mountGroup) {
    builtMount.mountGroup.position.y = builtMount.mountOffsetY;
    bodyGroup.add(builtMount.mountGroup);
  }
  riderGroup.position.y = builtMount.riderOffsetY;
  if (builtMount.mode === 'sit' || (mount === 'dragon')) {
    leftLeg.rotation.x = -0.95;
    rightLeg.rotation.x = -0.95;
    if (mount === 'corgi' || mount === 'dragon') {
      leftLeg.rotation.z = 0.28;
      rightLeg.rotation.z = -0.28;
    }
  }

  return {
    root,
    bodyGroup,
    riderGroup,
    leftLeg,
    rightLeg,
    leftArm,
    rightArm,
    mountMode: builtMount.mode,
    riderOffsetY: builtMount.riderOffsetY,
    labelHeight: builtMount.labelHeight,
    mountGroup: builtMount.mountGroup,
    mountOffsetY: builtMount.mountOffsetY,
    mountAnim: builtMount.anim,
  };
}
