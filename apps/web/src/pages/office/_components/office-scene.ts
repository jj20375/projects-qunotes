/**
 * @file office-scene.ts
 * 虛擬辦公室的 Three.js 3D 場景：負責 Low-Poly 辦公室建築、家具、3D 角色、補間移動、視角操作、CSS2D 姓名／泡泡與鍵盤／點擊尋路。
 * 不直接連 hub；自己的每一步透過 handlers.step 交給外層送出，其他人的變化由外層呼叫公開方法更新。
 * 效能設計：採「按需渲染（On-Demand Rendering）」，無移動、無鏡頭操作、無動畫時完全停止 RAF 迴圈（GPU 佔用趨近 0%）；
 * 動態期間鎖定 30 fps、分頁隱藏自動暫停、陰影貼圖僅在地圖載入或角色移動時更新、pixelRatio 上限 1.75。
 */
import * as THREE from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { CSS2DObject, CSS2DRenderer } from 'three/examples/jsm/renderers/CSS2DRenderer.js';
import type { Facing, OfficeMap, OfficeOccupant, OfficeSnapshot } from '@/shared/services/office-service';
import { facingTo, findPath, isWalkable, type Point } from './office-grid';
import { buildFloorAndWalls, buildFurniture, createAvatarRig, facingToYaw, OfficeAssetKit, type AvatarRig } from './office-models';
import { getOfficeThemePalette } from './office-themes';

const STEP_MS = 140;
const TWEEN_MS = 150;
const FRAME_INTERVAL_MS = 1000 / 30;
const MAX_PIXEL_RATIO = 1.75;
const CLICK_DRAG_THRESHOLD_PX = 6;
const STATUS_ICONS: Record<string, string> = { available: '', busy: '⛔', meeting: '📅', break: '☕', away: '🚶' };
const DIRECTIONS: Record<Facing, Point> = { up: { x: 0, y: -1 }, down: { x: 0, y: 1 }, left: { x: -1, y: 0 }, right: { x: 1, y: 0 } };

/** 場景對外層的回呼。 */
export interface OfficeSceneHandlers {
  /**
   * 自己的角色走了一步或原地轉向，由外層送給 hub 的 Move。
   * @param x 新的格子 X。
   * @param y 新的格子 Y。
   * @param facing 新的朝向。
   */
  step(x: number, y: number, facing: Facing): void;
}

interface MoveTween {
  fromX: number;
  fromZ: number;
  toX: number;
  toZ: number;
  startAt: number;
  duration: number;
}

interface AvatarView {
  occupant: OfficeOccupant;
  rig: AvatarRig;
  labelObject: CSS2DObject;
  statusEl: HTMLSpanElement;
  bubbleSlot: HTMLDivElement;
  emoteSlot: HTMLDivElement;
  bubbleTimer?: number;
  tween: MoveTween | null;
  targetYaw: number;
  walkPhase: number;
}

// 可輸入文字的欄位：唯讀（antd Select 沒開搜尋時的輸入框）與停用的不算，否則選完下拉後方向鍵會失效。
function focusedTextField(): HTMLElement | null {
  const element = document.activeElement;
  if (element instanceof HTMLInputElement || element instanceof HTMLTextAreaElement) return element.readOnly || element.disabled ? null : element;
  return element instanceof HTMLElement && element.isContentEditable ? element : null;
}

// 聊天輸入框有焦點時方向鍵要留給輸入框，不能同時讓角色亂走。
const isTyping = () => focusedTextField() !== null;

function shortestAngleDiff(from: number, to: number): number {
  let diff = ((to - from + Math.PI) % (Math.PI * 2)) - Math.PI;
  if (diff < -Math.PI) diff += Math.PI * 2;
  return diff;
}

/** 3D 辦公室場景：管理 WebGLRenderer、CSS2DRenderer、OrbitControls、地圖與在場角色。 */
export class OfficeScene {
  private readonly scene = new THREE.Scene();
  private readonly camera: THREE.PerspectiveCamera;
  private readonly renderer: THREE.WebGLRenderer;
  private readonly labelRenderer: CSS2DRenderer;
  private readonly controls: OrbitControls;
  private readonly hemiLight: THREE.HemisphereLight;
  private readonly sunLight: THREE.DirectionalLight;
  private readonly raycaster = new THREE.Raycaster();
  private readonly clickMarker: THREE.Mesh;
  private readonly resizeObserver: ResizeObserver;

  private kit = new OfficeAssetKit();
  private mapGroup: THREE.Group | null = null;
  private floorHitPlane: THREE.Mesh | null = null;
  private office: OfficeMap | null = null;
  private meId = '';
  private readonly avatars = new Map<string, AvatarView>();
  private readonly seatLabels = new Map<string, CSS2DObject>();
  private readonly pressedKeys = new Set<string>();
  private route: Point[] = [];
  private nextStepAt = 0;

  private rafId: number | null = null;
  private lastRenderAt = 0;
  private needsRender = true;
  private controlsActive = false;
  private cameraSettlingUntil = 0;
  private clickMarkerUntil = 0;
  private pointerDownPos: { x: number; y: number } | null = null;
  private destroyed = false;

  constructor(
    private readonly parent: HTMLElement,
    private readonly handlers: OfficeSceneHandlers,
  ) {
    const width = Math.max(1, parent.clientWidth);
    const height = Math.max(1, parent.clientHeight);

    this.camera = new THREE.PerspectiveCamera(38, width / height, 0.5, 160);
    this.renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'low-power' });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, MAX_PIXEL_RATIO));
    this.renderer.setSize(width, height);
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFShadowMap;
    // 僅在載入地圖或角色移動時更新陰影貼圖，旋轉鏡頭或靜止時不浪費 GPU。
    this.renderer.shadowMap.autoUpdate = false;
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.domElement.style.display = 'block';
    this.renderer.domElement.style.width = '100%';
    this.renderer.domElement.style.height = '100%';
    parent.appendChild(this.renderer.domElement);

    this.labelRenderer = new CSS2DRenderer();
    this.labelRenderer.setSize(width, height);
    this.labelRenderer.domElement.style.position = 'absolute';
    this.labelRenderer.domElement.style.inset = '0';
    this.labelRenderer.domElement.style.pointerEvents = 'none';
    this.labelRenderer.domElement.style.overflow = 'hidden';
    parent.appendChild(this.labelRenderer.domElement);

    this.controls = new OrbitControls(this.camera, this.renderer.domElement);
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.14;
    this.controls.screenSpacePanning = false;
    this.controls.minPolarAngle = Math.PI * 0.14;
    this.controls.maxPolarAngle = Math.PI * 0.44;
    this.controls.minDistance = 8;
    this.controls.maxDistance = 50;
    // 左鍵點擊為尋路、左鍵拖曳為平移、右鍵拖曳為旋轉、滾輪為縮放。
    this.controls.mouseButtons = {
      LEFT: THREE.MOUSE.PAN,
      MIDDLE: THREE.MOUSE.DOLLY,
      RIGHT: THREE.MOUSE.ROTATE,
    };
    this.controls.addEventListener('start', this.onControlsStart);
    this.controls.addEventListener('end', this.onControlsEnd);
    this.controls.addEventListener('change', this.onControlsChange);

    this.hemiLight = new THREE.HemisphereLight(0xfff8ef, 0x8d7b68, 1.05);
    this.scene.add(this.hemiLight);

    this.sunLight = new THREE.DirectionalLight(0xfff5e4, 1.15);
    this.sunLight.castShadow = true;
    this.sunLight.shadow.mapSize.set(1024, 1024);
    this.sunLight.shadow.bias = -0.0005;
    this.scene.add(this.sunLight);
    this.scene.add(this.sunLight.target);

    // 點擊地板尋路時的輕量光圈提示
    this.clickMarker = new THREE.Mesh(
      new THREE.RingGeometry(0.24, 0.36, 20),
      new THREE.MeshBasicMaterial({ color: 0x38bdf8, side: THREE.DoubleSide, transparent: true, opacity: 0.85 }),
    );
    this.clickMarker.rotation.x = -Math.PI / 2;
    this.clickMarker.position.y = 0.03;
    this.clickMarker.visible = false;
    this.scene.add(this.clickMarker);

    this.renderer.domElement.addEventListener('pointerdown', this.onPointerDown);
    this.renderer.domElement.addEventListener('pointerup', this.onPointerUp);
    this.renderer.domElement.addEventListener('contextmenu', this.onContextMenu);
    window.addEventListener('keydown', this.onKeyDown);
    window.addEventListener('keyup', this.onKeyUp);
    window.addEventListener('blur', this.onWindowBlur);
    document.addEventListener('visibilitychange', this.onVisibilityChange);

    this.resizeObserver = new ResizeObserver(() => this.resize());
    this.resizeObserver.observe(parent);
  }

  /**
   * 載入（或重新載入）整張 3D 辦公室：清掉舊地圖與角色，依快照重建。
   * @param snapshot JoinOffice 回傳的快照（地圖與在場者）。
   * @param meId 自己的 membershipId。
   */
  loadOffice(snapshot: OfficeSnapshot, meId: string): void {
    const isSameDepartmentLayout = this.office !== null
      && this.office.width === snapshot.map.width
      && this.office.height === snapshot.map.height;

    this.clearSceneContent();
    this.route = [];
    this.office = snapshot.map;
    this.meId = meId;

    const { map } = snapshot;
    const palette = getOfficeThemePalette(map.theme);
    this.scene.background = new THREE.Color(palette.background);
    this.hemiLight.color.setHex(palette.hemiSky);
    this.hemiLight.groundColor.setHex(palette.hemiGround);
    this.hemiLight.intensity = palette.hemiIntensity;
    this.sunLight.color.setHex(palette.sunColor);
    this.sunLight.intensity = palette.sunIntensity;

    // 緊貼地圖大小配置主光源與陰影視錐，讓 1024×1024 陰影貼圖發揮最高清晰度
    const cx = map.width / 2;
    const cz = map.height / 2;
    const span = Math.max(map.width, map.height) * 0.65;
    this.sunLight.position.set(cx + map.width * 0.38, 22, cz + map.height * 0.45);
    this.sunLight.target.position.set(cx, 0, cz);
    this.sunLight.shadow.camera.left = -span;
    this.sunLight.shadow.camera.right = span;
    this.sunLight.shadow.camera.top = span;
    this.sunLight.shadow.camera.bottom = -span;
    this.sunLight.shadow.camera.near = 2;
    this.sunLight.shadow.camera.far = 65;
    this.sunLight.shadow.camera.updateProjectionMatrix();

    const group = new THREE.Group();
    const { group: architecture, floorHitPlane } = buildFloorAndWalls(map, this.kit);
    const furniture = buildFurniture(map, this.kit);
    group.add(architecture, furniture);

    // 座位主人不在場時，空椅子上方顯示淡淡的名牌
    for (const seat of map.seats) {
      const el = document.createElement('div');
      el.textContent = seat.name;
      el.style.cssText = 'padding:1px 5px;border-radius:4px;font-size:11px;line-height:1.25;color:rgba(248,250,252,0.82);background:rgba(15,23,42,0.48);white-space:nowrap;user-select:none;';
      const label = new CSS2DObject(el);
      label.position.set(seat.x + 0.5, 0.52, seat.y + 0.5);
      group.add(label);
      this.seatLabels.set(seat.membershipId, label);
    }

    this.mapGroup = group;
    this.floorHitPlane = floorHitPlane;
    this.scene.add(group);

    snapshot.occupants.forEach((occupant) => this.upsertOccupant(occupant));

    if (!isSameDepartmentLayout) this.resetCamera();
    this.renderer.shadowMap.needsUpdate = true;
    this.requestFrame();
  }

  /** 將 3D 鏡頭重設為預設的 2.5D 等角斜俯全景視角。 */
  resetCamera(): void {
    if (!this.office) return;
    const cx = this.office.width / 2;
    const cz = this.office.height / 2;
    const aspect = Math.max(0.6, this.camera.aspect);
    // 依視窗寬高比自動推算合適距離，確保整間辦公室剛好填滿畫面不留過多黑邊
    const dist = Math.max(this.office.height * 1.02, (this.office.width / aspect) * 0.62);
    this.controls.target.set(cx, 0.3, cz + 0.4);
    this.camera.position.set(cx, dist * 0.88, cz + dist * 0.82);
    this.controls.update();
    this.cameraSettlingUntil = performance.now() + 250;
    this.requestFrame();
  }

  /**
   * 新增或覆寫一個 3D 角色（直接就定位，不做補間）。
   * @param occupant 在場者資料。
   */
  upsertOccupant(occupant: OfficeOccupant): void {
    const existing = this.avatars.get(occupant.membershipId);
    if (existing) {
      if (existing.occupant.avatarKey !== occupant.avatarKey) {
        this.rebuildAvatarRig(existing, occupant.avatarKey);
      }
      existing.occupant = occupant;
      existing.statusEl.textContent = STATUS_ICONS[occupant.status] ?? '';
      existing.tween = null;
      existing.targetYaw = facingToYaw(occupant.facing);
      existing.rig.root.position.set(occupant.x + 0.5, 0, occupant.y + 0.5);
      existing.rig.bodyGroup.rotation.y = existing.targetYaw;
      this.renderer.shadowMap.needsUpdate = true;
      this.requestFrame();
      return;
    }

    const rig = createAvatarRig(occupant.avatarKey, this.kit);
    const yaw = facingToYaw(occupant.facing);
    rig.root.position.set(occupant.x + 0.5, 0, occupant.y + 0.5);
    rig.bodyGroup.rotation.y = yaw;

    const wrapper = document.createElement('div');
    wrapper.style.cssText = 'display:flex;flex-direction:column;align-items:center;gap:2px;pointer-events:none;user-select:none;padding-bottom:14px;';

    const bubbleSlot = document.createElement('div');
    const emoteSlot = document.createElement('div');
    emoteSlot.style.cssText = 'display:flex;gap:2px;min-height:0;';

    const badge = document.createElement('div');
    badge.style.cssText = 'display:flex;align-items:center;gap:3px;padding:1px 6px;border-radius:999px;font-size:11px;font-weight:600;line-height:1.35;color:#fff;background:rgba(15,23,42,0.78);box-shadow:0 1px 4px rgba(0,0,0,0.35);white-space:nowrap;';
    const nameEl = document.createElement('span');
    nameEl.textContent = occupant.name;
    const statusEl = document.createElement('span');
    statusEl.textContent = STATUS_ICONS[occupant.status] ?? '';
    badge.append(nameEl, statusEl);
    wrapper.append(bubbleSlot, emoteSlot, badge);

    const labelObject = new CSS2DObject(wrapper);
    labelObject.position.set(0, rig.labelHeight, 0);
    rig.root.add(labelObject);
    this.scene.add(rig.root);

    this.avatars.set(occupant.membershipId, {
      occupant,
      rig,
      labelObject,
      statusEl,
      bubbleSlot,
      emoteSlot,
      tween: null,
      targetYaw: yaw,
      walkPhase: 0,
    });

    const seatLabel = this.seatLabels.get(occupant.membershipId);
    if (seatLabel) seatLabel.visible = false;
    this.renderer.shadowMap.needsUpdate = true;
    this.requestFrame();
  }

  /**
   * 移除離開的角色，並讓他的座位名牌重新顯示。
   * @param membershipId 離開者的 membershipId。
   */
  removeOccupant(membershipId: string): void {
    const view = this.avatars.get(membershipId);
    if (!view) return;
    if (view.bubbleTimer !== undefined) window.clearTimeout(view.bubbleTimer);
    view.labelObject.element.remove();
    this.scene.remove(view.rig.root);
    this.avatars.delete(membershipId);
    const seatLabel = this.seatLabels.get(membershipId);
    if (seatLabel) seatLabel.visible = true;
    this.renderer.shadowMap.needsUpdate = true;
    this.requestFrame();
  }

  /**
   * 移動角色；animate=false 用於自己被後端拉回或瞬移（回座位、接受敲門）。
   * @param membershipId 要移動的角色。
   * @param x 目標格子 X。
   * @param y 目標格子 Y。
   * @param facing 移動後的朝向。
   * @param animate 是否以補間滑過去；false 時直接定位，且自己的待走路徑會被清掉。
   */
  moveOccupant(membershipId: string, x: number, y: number, facing: Facing, animate = true): void {
    const view = this.avatars.get(membershipId);
    if (!view) return;
    if (membershipId === this.meId && !animate) this.route = [];
    view.occupant = { ...view.occupant, x, y, facing };
    view.targetYaw = facingToYaw(facing);
    const toX = x + 0.5;
    const toZ = y + 0.5;
    if (animate) {
      view.tween = {
        fromX: view.rig.root.position.x,
        fromZ: view.rig.root.position.z,
        toX,
        toZ,
        startAt: performance.now(),
        duration: TWEEN_MS,
      };
    } else {
      view.tween = null;
      view.rig.root.position.set(toX, 0, toZ);
      view.rig.bodyGroup.rotation.y = view.targetYaw;
      this.resetLimbs(view.rig);
      this.renderer.shadowMap.needsUpdate = true;
    }
    this.requestFrame();
  }

  /**
   * 更新角色頭上的狀態圖示。
   * @param membershipId 角色。
   * @param status 新狀態。
   */
  setStatus(membershipId: string, status: OfficeOccupant['status']): void {
    const view = this.avatars.get(membershipId);
    if (!view) return;
    view.occupant = { ...view.occupant, status };
    view.statusEl.textContent = STATUS_ICONS[status] ?? '';
    this.requestFrame();
  }

  /**
   * 更換角色外觀。
   * @param membershipId 角色。
   * @param avatarKey 新的角色代號（a1 至 a8）。
   */
  setAvatar(membershipId: string, avatarKey: string): void {
    const view = this.avatars.get(membershipId);
    if (!view || view.occupant.avatarKey === avatarKey) return;
    view.occupant = { ...view.occupant, avatarKey };
    this.rebuildAvatarRig(view, avatarKey);
    this.renderer.shadowMap.needsUpdate = true;
    this.requestFrame();
  }

  /**
   * 在角色頭上顯示一個表情符號，約三秒後淡出。
   * @param membershipId 角色。
   * @param icon 要顯示的表情符號。
   */
  showEmote(membershipId: string, icon: string): void {
    const view = this.avatars.get(membershipId);
    if (!view) return;
    const el = document.createElement('span');
    el.textContent = icon;
    el.style.cssText = 'font-size:18px;line-height:1;filter:drop-shadow(0 1px 2px rgba(0,0,0,0.45));transition:transform 0.6s ease,opacity 0.6s ease;';
    view.emoteSlot.appendChild(el);
    window.setTimeout(() => {
      el.style.transform = 'translateY(-14px)';
      el.style.opacity = '0';
    }, 2400);
    window.setTimeout(() => el.remove(), 3050);
    this.requestFrame();
  }

  /**
   * 在角色頭上顯示對話泡泡（5 秒後消失；新的泡泡會取代舊的）。
   * @param membershipId 發話者。
   * @param text 訊息內容，超過 60 字會截斷。
   */
  showBubble(membershipId: string, text: string): void {
    const view = this.avatars.get(membershipId);
    if (!view) return;
    if (view.bubbleTimer !== undefined) window.clearTimeout(view.bubbleTimer);
    view.bubbleSlot.replaceChildren();
    const bubble = document.createElement('div');
    bubble.textContent = text.length > 60 ? `${text.slice(0, 60)}…` : text;
    bubble.style.cssText = 'max-width:190px;padding:4px 8px;border-radius:10px;background:rgba(255,255,255,0.96);color:#0f172a;font-size:12px;line-height:1.35;box-shadow:0 2px 8px rgba(0,0,0,0.28);border:1px solid rgba(148,163,184,0.5);word-break:break-word;text-align:center;';
    view.bubbleSlot.appendChild(bubble);
    view.bubbleTimer = window.setTimeout(() => {
      view.bubbleSlot.replaceChildren();
      view.bubbleTimer = undefined;
    }, 5000);
    this.requestFrame();
  }

  /**
   * 讓自己的角色尋路走向目標格子（目標是家具時走到旁邊）。
   * @param target 目標格子。
   */
  walkTo(target: Point): void {
    const me = this.avatars.get(this.meId);
    if (!this.office || !me) return;
    this.route = findPath(this.office, me.occupant, target);
    if (this.route.length > 0) {
      const dest = this.route[this.route.length - 1];
      this.clickMarker.position.set(dest.x + 0.5, 0.035, dest.y + 0.5);
      this.clickMarker.visible = true;
      this.clickMarkerUntil = performance.now() + 700;
    }
    this.requestFrame();
  }

  /** 喚醒場景並排程一次畫面重繪。 */
  wake(): void {
    this.requestFrame();
  }

  /** 釋放所有事件監聽、DOM、幾何、材質、紋理與 WebGLContext。 */
  destroy(): void {
    if (this.destroyed) return;
    this.destroyed = true;
    if (this.rafId !== null) cancelAnimationFrame(this.rafId);
    this.rafId = null;

    this.resizeObserver.disconnect();
    this.controls.removeEventListener('start', this.onControlsStart);
    this.controls.removeEventListener('end', this.onControlsEnd);
    this.controls.removeEventListener('change', this.onControlsChange);
    this.controls.dispose();

    this.renderer.domElement.removeEventListener('pointerdown', this.onPointerDown);
    this.renderer.domElement.removeEventListener('pointerup', this.onPointerUp);
    this.renderer.domElement.removeEventListener('contextmenu', this.onContextMenu);
    window.removeEventListener('keydown', this.onKeyDown);
    window.removeEventListener('keyup', this.onKeyUp);
    window.removeEventListener('blur', this.onWindowBlur);
    document.removeEventListener('visibilitychange', this.onVisibilityChange);

    this.clearSceneContent();
    this.clickMarker.geometry.dispose();
    (this.clickMarker.material as THREE.Material).dispose();
    this.renderer.dispose();
    this.renderer.domElement.remove();
    this.labelRenderer.domElement.remove();
  }

  private clearSceneContent(): void {
    this.avatars.forEach((view) => {
      if (view.bubbleTimer !== undefined) window.clearTimeout(view.bubbleTimer);
      view.labelObject.element.remove();
      this.scene.remove(view.rig.root);
    });
    this.avatars.clear();
    this.seatLabels.forEach((label) => label.element.remove());
    this.seatLabels.clear();
    if (this.mapGroup) {
      this.scene.remove(this.mapGroup);
      this.mapGroup = null;
    }
    this.floorHitPlane = null;
    this.kit.dispose();
    this.kit = new OfficeAssetKit();
  }

  private rebuildAvatarRig(view: AvatarView, avatarKey: string): void {
    const pos = view.rig.root.position.clone();
    const yaw = view.rig.bodyGroup.rotation.y;
    view.rig.root.remove(view.labelObject);
    this.scene.remove(view.rig.root);
    const nextRig = createAvatarRig(avatarKey, this.kit);
    nextRig.root.position.copy(pos);
    nextRig.bodyGroup.rotation.y = yaw;
    view.labelObject.position.set(0, nextRig.labelHeight, 0);
    nextRig.root.add(view.labelObject);
    this.scene.add(nextRig.root);
    view.rig = nextRig;
  }

  private resetLimbs(rig: AvatarRig): void {
    if (rig.mountMode === 'walk' || rig.mountMode === 'stand') {
      rig.leftLeg.rotation.x = 0;
      rig.rightLeg.rotation.x = 0;
    }
    rig.leftArm.rotation.x = (rig.leftArm.userData.baseX as number | undefined) ?? 0;
    rig.rightArm.rotation.x = (rig.rightArm.userData.baseX as number | undefined) ?? 0;
    rig.riderGroup.position.y = rig.riderOffsetY;
    if (rig.mountGroup) rig.mountGroup.position.y = rig.mountOffsetY;
    if (rig.mountAnim) {
      if (rig.mountAnim.kind === 'legs') {
        rig.mountAnim.leftA.rotation.x = 0;
        rig.mountAnim.rightA.rotation.x = 0;
        if (rig.mountAnim.leftB) rig.mountAnim.leftB.rotation.x = 0;
        if (rig.mountAnim.rightB) rig.mountAnim.rightB.rotation.x = 0;
      } else {
        rig.mountAnim.leftA.rotation.z = 0;
        rig.mountAnim.rightA.rotation.z = 0;
      }
    }
  }

  private resize(): void {
    if (this.destroyed) return;
    const width = Math.max(1, this.parent.clientWidth);
    const height = Math.max(1, this.parent.clientHeight);
    this.camera.aspect = width / height;
    this.camera.updateProjectionMatrix();
    this.renderer.setSize(width, height);
    this.labelRenderer.setSize(width, height);
    this.requestFrame();
  }

  private requestFrame(): void {
    if (this.destroyed || document.hidden) return;
    this.needsRender = true;
    if (this.rafId === null) {
      this.rafId = requestAnimationFrame(this.tick);
    }
  }

  private readonly tick = (now: number): void => {
    this.rafId = null;
    if (this.destroyed || document.hidden) return;

    // 鎖定上限 30 fps，降低筆電長期開著辦公室分頁的功耗
    if (now - this.lastRenderAt < FRAME_INTERVAL_MS && !this.needsRender) {
      this.rafId = requestAnimationFrame(this.tick);
      return;
    }

    const active = this.stepSimulation(now);
    if (this.needsRender || active) {
      this.controls.update();
      this.renderer.render(this.scene, this.camera);
      this.labelRenderer.render(this.scene, this.camera);
      this.lastRenderAt = now;
      this.needsRender = false;
    }

    // 無任何動態時徹底停止 RAF 迴圈（GPU 佔用歸零），直到下次操作或伺服器事件才喚醒
    if (active) {
      this.rafId = requestAnimationFrame(this.tick);
    }
  };

  private stepSimulation(now: number): boolean {
    let active = this.controlsActive || now < this.cameraSettlingUntil;

    // 點擊目標光圈淡出
    if (this.clickMarker.visible) {
      const remain = this.clickMarkerUntil - now;
      if (remain <= 0) {
        this.clickMarker.visible = false;
        this.needsRender = true;
      } else {
        const ratio = remain / 700;
        const scale = 1 + (1 - ratio) * 0.45;
        this.clickMarker.scale.set(scale, scale, 1);
        (this.clickMarker.material as THREE.MeshBasicMaterial).opacity = ratio * 0.85;
        active = true;
      }
    }

    // 鍵盤與路徑逐步移動自己的角色
    const me = this.avatars.get(this.meId);
    if (this.office && me) {
      const direction = isTyping() ? null : this.pressedDirection();
      if (direction) {
        this.route = [];
        active = true;
      }
      if (this.route.length > 0) active = true;

      if (now >= this.nextStepAt && (direction || this.route.length > 0)) {
        const from = me.occupant;
        const next = direction
          ? { x: from.x + DIRECTIONS[direction].x, y: from.y + DIRECTIONS[direction].y }
          : this.route.shift();
        if (next) {
          const facing = direction ?? facingTo(from, next);
          const target = isWalkable(this.office, next.x, next.y) ? next : { x: from.x, y: from.y };
          if (target.x !== from.x || target.y !== from.y || facing !== from.facing) {
            this.moveOccupant(this.meId, target.x, target.y, facing);
            this.handlers.step(target.x, target.y, facing);
          }
          this.nextStepAt = now + STEP_MS;
        }
      }
    }

    // 更新所有角色的位移補間、面向旋轉與四肢走路擺動
    let anyMoved = false;
    this.avatars.forEach((view) => {
      const yawDiff = shortestAngleDiff(view.rig.bodyGroup.rotation.y, view.targetYaw);
      if (Math.abs(yawDiff) > 0.02) {
        view.rig.bodyGroup.rotation.y += yawDiff * 0.35;
        active = true;
      } else {
        view.rig.bodyGroup.rotation.y = view.targetYaw;
      }

      if (view.tween) {
        const progress = Math.min(1, (now - view.tween.startAt) / view.tween.duration);
        const x = view.tween.fromX + (view.tween.toX - view.tween.fromX) * progress;
        const z = view.tween.fromZ + (view.tween.toZ - view.tween.fromZ) * progress;
        view.rig.root.position.set(x, 0, z);
        view.walkPhase += 0.55;
        const swing = Math.sin(view.walkPhase) * 0.52;
        const leftArmBase = (view.rig.leftArm.userData.baseX as number | undefined) ?? 0;
        const rightArmBase = (view.rig.rightArm.userData.baseX as number | undefined) ?? 0;

        if (view.rig.mountMode === 'walk') {
          view.rig.leftLeg.rotation.x = swing;
          view.rig.rightLeg.rotation.x = -swing;
          view.rig.leftArm.rotation.x = leftArmBase - swing * 0.7;
          view.rig.rightArm.rotation.x = rightArmBase + swing * 0.45;
        } else if (view.rig.mountMode === 'float') {
          const bob = Math.sin(view.walkPhase * 1.1) * 0.055;
          view.rig.riderGroup.position.y = view.rig.riderOffsetY + bob;
          if (view.rig.mountGroup) view.rig.mountGroup.position.y = view.rig.mountOffsetY + bob;
        } else if (view.rig.mountMode === 'stand') {
          view.rig.leftArm.rotation.x = leftArmBase - swing * 0.25;
          view.rig.rightArm.rotation.x = rightArmBase + swing * 0.25;
        }

        if (view.rig.mountAnim?.kind === 'legs') {
          const trot = Math.sin(view.walkPhase * 1.6) * 0.65;
          view.rig.mountAnim.leftA.rotation.x = trot;
          view.rig.mountAnim.rightA.rotation.x = -trot;
          if (view.rig.mountAnim.leftB) view.rig.mountAnim.leftB.rotation.x = -trot;
          if (view.rig.mountAnim.rightB) view.rig.mountAnim.rightB.rotation.x = trot;
        } else if (view.rig.mountAnim?.kind === 'wings') {
          const flap = Math.sin(view.walkPhase * 1.4) * 0.48;
          view.rig.mountAnim.leftA.rotation.z = flap;
          view.rig.mountAnim.rightA.rotation.z = -flap;
        }
        anyMoved = true;

        if (progress >= 1) {
          view.tween = null;
          this.resetLimbs(view.rig);
        } else {
          active = true;
        }
      }
    });

    if (anyMoved) {
      this.renderer.shadowMap.needsUpdate = true;
      this.needsRender = true;
    }

    return active;
  }

  // 依目前鏡頭水平方位把 WASD／方向鍵映射到最直覺的螢幕四方向（旋轉 3D 鏡頭後按「上」依然往畫面上方走）
  private pressedDirection(): Facing | null {
    const keys = this.pressedKeys;
    let screenDir: 'up' | 'down' | 'left' | 'right' | null = null;
    if (keys.has('ArrowUp') || keys.has('KeyW')) screenDir = 'up';
    else if (keys.has('ArrowDown') || keys.has('KeyS')) screenDir = 'down';
    else if (keys.has('ArrowLeft') || keys.has('KeyA')) screenDir = 'left';
    else if (keys.has('ArrowRight') || keys.has('KeyD')) screenDir = 'right';
    if (!screenDir) return null;

    const azimuth = this.controls.getAzimuthalAngle();
    // 將鏡頭方位角對齊到最近的 90° 象限：0 代表由南往北看（預設方向）
    const quadrant = ((Math.round(azimuth / (Math.PI / 2)) % 4) + 4) % 4;
    const order: Facing[] = ['up', 'left', 'down', 'right'];
    const baseIndex = order.indexOf(screenDir);
    return order[(baseIndex + quadrant) % 4];
  }

  private readonly onControlsStart = (): void => {
    this.controlsActive = true;
    this.requestFrame();
  };

  private readonly onControlsEnd = (): void => {
    this.controlsActive = false;
    this.cameraSettlingUntil = performance.now() + 400;
    this.requestFrame();
  };

  private readonly onControlsChange = (): void => {
    this.requestFrame();
  };

  private readonly onContextMenu = (event: MouseEvent): void => {
    event.preventDefault();
  };

  private readonly onPointerDown = (event: PointerEvent): void => {
    focusedTextField()?.blur();
    if (event.button === 0) {
      this.pointerDownPos = { x: event.clientX, y: event.clientY };
    }
    this.requestFrame();
  };

  private readonly onPointerUp = (event: PointerEvent): void => {
    if (event.button !== 0 || !this.pointerDownPos || !this.floorHitPlane || !this.office) {
      this.pointerDownPos = null;
      return;
    }
    const dx = event.clientX - this.pointerDownPos.x;
    const dy = event.clientY - this.pointerDownPos.y;
    this.pointerDownPos = null;
    if (Math.hypot(dx, dy) >= CLICK_DRAG_THRESHOLD_PX) return;

    const rect = this.renderer.domElement.getBoundingClientRect();
    const ndc = new THREE.Vector2(
      ((event.clientX - rect.left) / rect.width) * 2 - 1,
      -((event.clientY - rect.top) / rect.height) * 2 + 1,
    );
    this.raycaster.setFromCamera(ndc, this.camera);
    const hits = this.raycaster.intersectObject(this.floorHitPlane, false);
    if (hits.length === 0) return;
    const point = hits[0].point;
    this.walkTo({ x: Math.floor(point.x), y: Math.floor(point.z) });
  };

  private readonly onKeyDown = (event: KeyboardEvent): void => {
    if (isTyping()) return;
    if (['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'KeyW', 'KeyA', 'KeyS', 'KeyD'].includes(event.code)) {
      if (event.code.startsWith('Arrow')) event.preventDefault();
      this.pressedKeys.add(event.code);
      this.requestFrame();
    }
  };

  private readonly onKeyUp = (event: KeyboardEvent): void => {
    this.pressedKeys.delete(event.code);
  };

  private readonly onWindowBlur = (): void => {
    this.pressedKeys.clear();
  };

  private readonly onVisibilityChange = (): void => {
    if (!document.hidden) this.requestFrame();
  };
}

/**
 * 建立 Three.js 3D 辦公室場景；呼叫端以動態 import 載入此模組，Three.js 只在 /office 下載。
 * @param parent 放 WebGL canvas 與 CSS2D 圖層的容器元素，尺寸會透過 ResizeObserver 自動同步。
 * @param handlers 場景對外層的回呼。
 * @param onAssetsFailed WebGL 無法初始化時呼叫一次，讓外層提示使用者。
 * @returns 場景建立完成後 resolve，附上 game（離開頁面時 destroy）與 scene。
 */
export function createOfficeGame(
  parent: HTMLElement,
  handlers: OfficeSceneHandlers,
  onAssetsFailed?: () => void,
): Promise<{ game: { destroy(removeCanvas?: boolean): void }; scene: OfficeScene }> {
  return new Promise((resolve, reject) => {
    try {
      const scene = new OfficeScene(parent, handlers);
      resolve({
        game: { destroy: () => scene.destroy() },
        scene,
      });
    } catch (error) {
      onAssetsFailed?.();
      reject(error);
    }
  });
}
