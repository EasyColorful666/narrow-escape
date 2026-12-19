import { Room, decodeJson, defineRoom, type Client, type RoomContext } from "@cysj/room";

// ---------------------------------------------------------------- 客户端 -> Room
const OP_HELLO = "1"; // reliable: { name }
const OP_STATE = "2"; // unreliable: 玩家自报状态快照
const OP_EVENT = "3"; // reliable: 玩法事件（建造 / 拆除 / 僵尸受击 / 僵尸倒下 / 喊叫）

// ---------------------------------------------------------------- Room -> 客户端
const OUT_WELCOME = 10; // reliable: { you, roomId, matchKey, max, players, builds }
const OUT_ROSTER = 11;  // reliable: { players }
const OUT_STATE = 12;   // unreliable: 4Hz 汇总快照 { t, p: [...] }
const OUT_EVENT = 13;   // reliable: 玩法事件转发

const SNAPSHOT_INTERVAL_MS = 250; // 4Hz，符合"非事件驱动的快照不超过 4Hz"
const WORLD_LIMIT = 640;
const MAX_BUILDS = 200;
const MAX_NAME_LEN = 16;
const MAX_SHOUT_LEN = 40;
const MAX_STATE_PER_SEC = 15;
const MAX_EVENT_PER_SEC = 20;
const MAX_PAYLOAD_BYTES = 2048;
const BUILD_KINDS = new Set(["wall", "house_wall", "floor", "roof", "spike", "campfire"]);

type PlayerState = {
  name: string;
  online: boolean;
  x: number;
  y: number;
  z: number;
  yaw: number;
  cr: boolean; // 蹲伏
  hp: number;
  dead: boolean;
  drv: number; // 是否在开车
  veh: number; // 车辆下标（-1 = 无）
  vx: number;
  vy: number;
  vz: number;
  vyaw: number;
  seq: number; // 客户端状态序号
  evt: number; // 客户端事件序号
  rst: number; // 限流窗口起点（unix ms）
  rsc: number; // 窗口内状态包计数
  rec: number; // 窗口内事件包计数
};

type BuildRecord = {
  id: number;
  kind: string;
  x: number;
  y: number;
  z: number;
  rot: number;
  by: string;
  nid: number; // 发起端本地编号，用于回执对账
};

type RoomState = {
  players: Record<string, PlayerState>;
  builds: BuildRecord[];
  nextBuildId: number;
  accMs: number; // 快照节拍累加器
  snapSeq: number; // 快照序号
};

function finite(value: unknown, min: number, max: number, fallback = 0): number {
  return typeof value === "number" && Number.isFinite(value) && value >= min && value <= max ? value : fallback;
}

function clampNum(value: unknown, min: number, max: number, fallback = 0): number {
  if (typeof value !== "number" || !Number.isFinite(value)) return fallback;
  return Math.min(max, Math.max(min, value));
}

function parseObject(payload: Uint8Array): Record<string, unknown> | null {
  try {
    const value = decodeJson(payload);
    return value !== null && typeof value === "object" && !Array.isArray(value)
      ? (value as Record<string, unknown>)
      : null;
  } catch {
    return null;
  }
}

/**
 * 窄境逃生 · 联机合作（长运行房间，允许中途加入/离开）。
 *
 * 信任模型（客户端权威 + Room 校验转发）：
 *   · 玩家移动/姿态/血量由客户端自报（候选状态），Room 做范围夹取、序号递增与频率限制后
 *     以 4Hz 汇总快照转发；无法防止客户端篡改坐标/血量，只用于合作展示，不做反作弊保证。
 *   · 建造/拆除/僵尸受击/喊叫走可靠事件通道，Room 校验类型、范围、长度、频率，分配建造编号并广播。
 *   · 房间状态（players / builds / nextBuildId）全部放在 this.state 里，可被平台存档与迁移。
 */
class CoopSurvivalRoom extends Room<RoomState> {
  constructor() {
    super();

    this.onMessage(OP_HELLO, (client, payload) => {
      const msg = this.readObject(payload);
      if (!msg) return;
      const p = this.touch(client);
      if (!p) return;
      if (typeof msg.name === "string") {
        p.name = msg.name.trim().replace(/\s+/g, " ").slice(0, MAX_NAME_LEN);
      }
      this.sendWelcome(client.userId);
      this.broadcastRoster();
    });

    this.onMessage(OP_STATE, (client, payload) => {
      if (payload.byteLength > MAX_PAYLOAD_BYTES) return;
      const p = this.touch(client);
      if (!p || !this.allow(client.userId, "state")) return;
      const msg = this.readObject(payload);
      if (!msg) return;
      const seq = finite(msg.seq, 0, 1e12, 0);
      if (seq <= p.seq) return; // 乱序/重放直接丢
      p.seq = seq;
      p.x = clampNum(msg.x, -WORLD_LIMIT, WORLD_LIMIT);
      p.y = clampNum(msg.y, -50, 400, p.y);
      p.z = clampNum(msg.z, -WORLD_LIMIT, WORLD_LIMIT);
      p.yaw = clampNum(msg.yaw, 0, 720, p.yaw);
      p.cr = msg.cr === true;
      p.hp = clampNum(msg.hp, 0, 100, p.hp);
      p.dead = msg.dead === true;
      p.drv = msg.drv === true ? 1 : 0;
      p.veh = Math.floor(clampNum(msg.veh, -1, 7, -1));
      p.vx = clampNum(msg.vx, -80, 80);
      p.vy = clampNum(msg.vy, -40, 40, p.y);
      p.vz = clampNum(msg.vz, -80, 80);
      p.vyaw = clampNum(msg.vyaw, 0, 720, p.yaw);
    });

    this.onMessage(OP_EVENT, (client, payload) => {
      if (payload.byteLength > MAX_PAYLOAD_BYTES) return;
      const p = this.touch(client);
      if (!p || !this.allow(client.userId, "events")) return;
      const msg = this.readObject(payload);
      if (!msg) return;
      const seq = finite(msg.seq, 0, 1e12, 0);
      if (seq <= p.evt) return;
      p.evt = seq;

      switch (msg.t) {
        case "build":
          this.handleBuild(client.userId, msg);
          break;
        case "unbuild":
          this.handleUnbuild(msg);
          break;
        case "zhit":
          this.relayZombieHit(client.userId, msg);
          break;
        case "zdead":
          this.relayZombieDead(client.userId, msg);
          break;
        case "shout":
          this.handleShout(client.userId, msg);
          break;
        default:
          break;
      }
    });
  }

  onCreate(context: RoomContext): void {
    this.context = context;
    this.setState({ players: {}, builds: [], nextBuildId: 1, accMs: 0, snapSeq: 0 });
    // 长运行房间：一直对公开匹配与房间邀请开放，中途可加入
    this.releaseRoom();
    this.log("info", `coop_room_created room=${context.roomId} matchKey=${context.matchKey} max=${context.maxPlayers}`);
  }

  onJoin(client: Client): void {
    if (!this.state.players[client.userId]) {
      this.state.players[client.userId] = this.blankPlayer();
    }
    this.state.players[client.userId]!.online = true;
    this.sendWelcome(client.userId);
    this.broadcastRoster();
    this.log("info", `player_join user=${client.userId} total=${Object.keys(this.state.players).length}`);
  }

  onDisconnect(client: Client, _reason: string): void {
    const p = this.state.players[client.userId];
    if (!p) return;
    p.online = false; // 保留座位等待重连
    this.broadcastRoster();
  }

  onReconnect(client: Client): void {
    const p = this.state.players[client.userId] ?? this.blankPlayer();
    p.online = true;
    this.state.players[client.userId] = p;
    this.sendWelcome(client.userId);
    this.broadcastRoster();
  }

  onLeave(client: Client, _reason: string): void {
    delete this.state.players[client.userId];
    this.broadcastRoster();
    this.log("info", `player_leave user=${client.userId} total=${Object.keys(this.state.players).length}`);
  }

  onTick(deltaMs: number): void {
    this.state.accMs += deltaMs;
    if (this.state.accMs < SNAPSHOT_INTERVAL_MS) return;
    this.state.accMs -= SNAPSHOT_INTERVAL_MS;
    if (this.state.accMs > SNAPSHOT_INTERVAL_MS * 4) this.state.accMs = 0; // 不积压

    const players: Record<string, unknown>[] = [];
    for (const userId of Object.keys(this.state.players)) {
      const p = this.state.players[userId]!;
      if (!p.online) continue;
      players.push({
        u: userId,
        x: p.x,
        y: p.y,
        z: p.z,
        yaw: p.yaw,
        cr: p.cr,
        hp: p.hp,
        dead: p.dead,
        drv: p.drv,
        veh: p.veh,
        vx: p.vx,
        vy: p.vy,
        vz: p.vz,
        vyaw: p.vyaw,
      });
    }
    if (players.length === 0) return;
    this.state.snapSeq++;
    this.broadcastJsonOn("state-unreliable", String(OUT_STATE), { t: this.state.snapSeq, p: players });
  }

  // ------------------------------------------------------------ 内部
  private blankPlayer(): PlayerState {
    return {
      name: "",
      online: true,
      x: 0,
      y: 40,
      z: 0,
      yaw: 0,
      cr: false,
      hp: 100,
      dead: false,
      drv: 0,
      veh: -1,
      vx: 0,
      vy: 40,
      vz: 0,
      vyaw: 0,
      seq: 0,
      evt: 0,
      rst: 0,
      rsc: 0,
      rec: 0,
    };
  }

  private readObject(payload: Uint8Array): Record<string, unknown> | null {
    return parseObject(payload);
  }

  /** 只接受已入座（onJoin 之后）的客户端；未入座的直接忽略。 */
  private touch(client: Client): PlayerState | null {
    const p = this.state.players[client.userId];
    if (!p) return null;
    p.online = true;
    return p;
  }

  private allow(userId: string, kind: "state" | "events"): boolean {
    const p = this.state.players[userId];
    if (!p) return false;
    const now = Number(this.unixTimeMillis());
    if (now - p.rst >= 1000) {
      p.rst = now;
      p.rsc = 0;
      p.rec = 0;
    }
    if (kind === "state") {
      if (p.rsc >= MAX_STATE_PER_SEC) return false;
      p.rsc++;
      return true;
    }
    if (p.rec >= MAX_EVENT_PER_SEC) return false;
    p.rec++;
    return true;
  }

  private sendWelcome(userId: string): void {
    const p = this.state.players[userId];
    if (!p) return;
    const players = Object.keys(this.state.players).map((id) => {
      const q = this.state.players[id]!;
      return {
        u: id,
        name: q.name,
        online: q.online,
        x: q.x,
        y: q.y,
        z: q.z,
        yaw: q.yaw,
        cr: q.cr,
        hp: q.hp,
        dead: q.dead,
        drv: q.drv,
        veh: q.veh,
        vx: q.vx,
        vy: q.vy,
        vz: q.vz,
        vyaw: q.vyaw,
      };
    });
    this.sendToUserJson(userId, String(OUT_WELCOME), {
      you: userId,
      roomId: this.context.roomId,
      matchKey: this.context.matchKey,
      max: this.context.maxPlayers,
      players,
      builds: this.state.builds.map((b) => ({
        id: b.id,
        kind: b.kind,
        x: b.x,
        y: b.y,
        z: b.z,
        rot: b.rot,
        by: b.by,
      })),
    });
  }

  private broadcastRoster(): void {
    const players = Object.keys(this.state.players).map((id) => {
      const q = this.state.players[id]!;
      return { u: id, name: q.name, online: q.online };
    });
    this.broadcastJson(String(OUT_ROSTER), { players });
  }

  private handleBuild(userId: string, msg: Record<string, unknown>): void {
    const kind = typeof msg.kind === "string" ? msg.kind : "";
    if (!BUILD_KINDS.has(kind)) return;
    const x = finite(msg.x, -WORLD_LIMIT, WORLD_LIMIT, NaN);
    const y = finite(msg.y, -50, 400, NaN);
    const z = finite(msg.z, -WORLD_LIMIT, WORLD_LIMIT, NaN);
    if (!Number.isFinite(x) || !Number.isFinite(y) || !Number.isFinite(z)) return;
    const rot = clampNum(msg.rot, 0, 360, 0);
    const nid = Math.floor(clampNum(msg.nid, -2147483648, 2147483647, 0));

    if (this.state.builds.length >= MAX_BUILDS) {
      // 到上限了：拆掉最老的一件，保证状态有界
      const oldest = this.state.builds.shift();
      if (oldest) this.broadcastJson(String(OUT_EVENT), { t: "unbuild", id: oldest.id });
    }
    const rec: BuildRecord = { id: this.state.nextBuildId++, kind, x, y, z, rot, by: userId, nid };
    this.state.builds.push(rec);
    this.broadcastJson(String(OUT_EVENT), {
      t: "build",
      id: rec.id,
      uid: userId,
      nid: rec.nid,
      kind: rec.kind,
      x: rec.x,
      y: rec.y,
      z: rec.z,
      rot: rec.rot,
    });
  }

  private handleUnbuild(msg: Record<string, unknown>): void {
    const id = Math.floor(clampNum(msg.id, 0, 2147483647, -1));
    if (id < 0) return;
    const idx = this.state.builds.findIndex((b) => b.id === id);
    if (idx < 0) return;
    this.state.builds.splice(idx, 1);
    this.broadcastJson(String(OUT_EVENT), { t: "unbuild", id });
  }

  private relayZombieHit(userId: string, msg: Record<string, unknown>): void {
    const x = finite(msg.x, -WORLD_LIMIT, WORLD_LIMIT, NaN);
    const y = finite(msg.y, -50, 400, NaN);
    const z = finite(msg.z, -WORLD_LIMIT, WORLD_LIMIT, NaN);
    if (!Number.isFinite(x) || !Number.isFinite(y) || !Number.isFinite(z)) return;
    const dmg = clampNum(msg.dmg, 0, 2000, 0);
    if (dmg <= 0) return;
    const payload = { t: "zhit", uid: userId, x, y, z, dmg, head: msg.head === true };
    this.broadcastToOthers(userId, payload);
  }

  private relayZombieDead(userId: string, msg: Record<string, unknown>): void {
    const x = finite(msg.x, -WORLD_LIMIT, WORLD_LIMIT, NaN);
    const y = finite(msg.y, -50, 400, NaN);
    const z = finite(msg.z, -WORLD_LIMIT, WORLD_LIMIT, NaN);
    if (!Number.isFinite(x) || !Number.isFinite(y) || !Number.isFinite(z)) return;
    this.broadcastToOthers(userId, { t: "zdead", uid: userId, x, y, z });
  }

  private handleShout(userId: string, msg: Record<string, unknown>): void {
    const raw = typeof msg.text === "string" ? msg.text.trim().replace(/\s+/g, " ") : "";
    if (!raw) return;
    const text = [...raw].slice(0, MAX_SHOUT_LEN).join("");
    this.broadcastJson(String(OUT_EVENT), { t: "shout", uid: userId, text });
  }

  private broadcastToOthers(senderId: string, payload: Record<string, unknown>): void {
    for (const userId of Object.keys(this.state.players)) {
      if (userId === senderId) continue;
      if (!this.state.players[userId]!.online) continue;
      this.sendToUserJson(userId, String(OUT_EVENT), payload);
    }
  }
}

export default defineRoom(CoopSurvivalRoom);
