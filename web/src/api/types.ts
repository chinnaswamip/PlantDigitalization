export type MachineStatus = 'running' | 'warning' | 'stopped' | 'idle' | 'offline';

export interface Branding {
  productName: string;
  customer: { name: string; shortName: string; site: string; department: string; primaryColor: string; logoUrl: string | null };
  vendor: { name: string; legalSuffix: string; fullName: string; website: string; supportEmail: string; logoUrl: string | null };
  version: string;
}

export interface PlantAccess {
  id: string;
  code: string;
  name: string;
  timeZone: string;
  roles: string[];
  permissions: string[];
  seesAllMachines: boolean;
}

export interface Me {
  id: string;
  userName: string;
  email: string | null;
  displayName: string;
  preferredLanguage: string;
  mustChangePassword: boolean;
  isSuperAdmin: boolean;
  permissions: string[];
  plants: PlantAccess[];
}

export interface MachineState {
  machineId: string;
  status: MachineStatus;
  statusSinceUtc: string | null;
  redOn: boolean;
  yellowOn: boolean;
  greenOn: boolean;
  redBlinking: boolean;
  yellowBlinking: boolean;
  greenBlinking: boolean;
  isOffline: boolean;
  lastSeenUtc: string | null;
  lastHeartbeatUtc: string | null;
  uptimeSeconds: number | null;
  wifiRssi: number | null;
  firmware: string | null;
  ipAddress: string | null;
}

export type LampColor = 'red' | 'amber' | 'yellow' | 'green' | 'blue' | 'white';
export type LampSignal = 'running' | 'warning' | 'stopped';
export const LAMP_COLORS: LampColor[] = ['red', 'amber', 'yellow', 'green', 'blue', 'white'];
export const LAMP_SIGNALS: LampSignal[] = ['running', 'warning', 'stopped'];

/** One lamp on a tower, top first. The signal is what it means; the colour is only how it is drawn. */
export interface Lamp { position: number; color: LampColor; signal: LampSignal }
export interface AdminLamp extends Lamp { topic: string }

export interface FloorMachine {
  id: string;
  machineNumber: number;
  displayName: string;
  lamps: Lamp[];
  lineId: string | null;
  sortOrder: number;
  state: MachineState;
}

export interface LayoutCell { row: number; column: number; machineId: string | null; label: string | null }

export interface FloorLayout {
  id: string;
  plantId: string;
  name: string;
  rows: number;
  columns: number;
  sortOrder: number;
  isDefault: boolean;
  version: number;
  updatedUtc: string;
  cells: LayoutCell[];
}

export interface FloorResponse { machines: FloorMachine[]; layouts: FloorLayout[]; serverTimeUtc: string }

export interface Segment { startUtc: string; endUtc: string; kind: 'running' | 'stopped' | 'idle' | 'offline' | 'unknown' }

/** Figures shared by a machine, a board and the whole selection. Hours are machine-hours. */
export interface PeriodFigures {
  runningHours: number;
  stoppedHours: number;
  idleHours: number;
  offlineHours: number;
  stops: number;
  starts: number;
  shortStops: number;
  shortStopHours: number;
  uptimePercent: number;
  /** Mean running time between stops (MTBF); null when it never stopped. */
  mtbfMinutes: number | null;
  /** Mean stop length, the time to restart (MTTR); null when it never stopped. */
  mttrMinutes: number | null;
  monitoredPercent: number | null;
  dropouts: number;
}

export interface MachineDay {
  date: string;
  didWork: boolean;
  hasConnectivityData: boolean;
  runningHours: number;
  stoppedHours: number;
  idleHours: number;
  offlineHours: number;
  stops: number;
  uptimePercent: number;
  firstRunUtc: string | null;
  lastRunUtc: string | null;
}

export interface MachinePeriod extends PeriodFigures {
  machineId: string;
  machineNumber: number;
  displayName: string;
  layouts: string[];
  currentStatus: MachineStatus;
  daysWorked: number;
  longestStopMinutes: number;
  avgFirstRunMinutes: number | null;
  avgLastRunMinutes: number | null;
  previousUptimePercent: number | null;
  previousStoppedHours: number | null;
  previousStops: number | null;
  days: MachineDay[];
  segments: Segment[] | null;
}

export interface PeriodSummary extends PeriodFigures {
  machineCount: number;
  machinesWorked: number;
  machineDaysWorked: number;
  avgFirstRunMinutes: number | null;
}

export interface LayoutFigures extends PeriodFigures { layoutId: string; name: string; machineCount: number }

export interface PeriodDay {
  date: string;
  runningHours: number;
  stoppedHours: number;
  stops: number;
  machinesWorked: number;
  uptimePercent: number;
  hourRunning: number[];
  hourStopped: number[];
  hourIdle: number[];
  hourOffline: number[];
}

export interface StopBucket { key: string; fromMinutes: number; toMinutes: number | null; count: number; minutes: number }

/** startedBefore: already stopped when the period began, so its true start (and length) is earlier. */
export interface StopPeriod { machineId: string; displayName: string; startUtc: string; endUtc: string; startedBefore: boolean; ongoing: boolean; minutes: number }

export interface PeriodReport {
  from: string;
  to: string;
  previousFrom: string;
  previousTo: string;
  timeZone: string;
  dayCount: number;
  isLive: boolean;
  windowStartUtc: string;
  windowEndUtc: string;
  clampUtc: string;
  summary: PeriodSummary;
  previous: PeriodSummary;
  machines: MachinePeriod[];
  days: PeriodDay[];
  layouts: LayoutFigures[];
  stopProfile: StopBucket[];
  longestStops: StopPeriod[];
}

export interface HealthRow {
  machineId: string;
  machineNumber: number;
  displayName: string;
  lamps: Lamp[];
  state: MachineState;
  heartbeatOverdue: boolean;
  beatsLastHour: number;
  beatsExpectedPerHour: number;
}

export interface Heartbeat {
  id: number;
  timestampUtc: string;
  uptimeSeconds: number | null;
  wifiRssi: number | null;
  firmware: string | null;
  ipAddress: string | null;
  redOn: boolean | null;
  yellowOn: boolean | null;
  greenOn: boolean | null;
}

export interface AdminMachine {
  id: string;
  plantId: string;
  lineId: string | null;
  machineNumber: number;
  displayName: string;
  sortOrder: number;
  isActive: boolean;
  lamps: AdminLamp[];
  heartbeatTopic: string | null;
}

export interface RoleDefinition { key: string; name: string; description: string; globalScope: boolean; seesAllMachinesInScope: boolean; permissions: string[] }

export interface AdminUser {
  id: string;
  userName: string;
  email: string | null;
  displayName: string;
  isActive: boolean;
  preferredLanguage: string;
  lastSignInUtc: string | null;
  createdUtc: string;
  lockedOut: boolean;
  mustChangePassword: boolean;
  roles: { roleKey: string; plantId: string | null }[];
  machineIds: string[];
}

export interface OrgPlant {
  id: string;
  code: string;
  name: string;
  timeZone: string;
  isActive: boolean;
  sections: { id: string; name: string; sortOrder: number; lines: { id: string; code: string; name: string; sortOrder: number; sectionId: string }[] }[];
}

export interface AuditRow {
  id: number;
  timestampUtc: string;
  userName: string;
  action: string;
  entityType: string;
  entityId: string;
  plantId: string | null;
  details: string | null;
  ipAddress: string | null;
}

export const Permissions = {
  UsersManage: 'platform.users.manage',
  OrganisationManage: 'platform.organisation.manage',
  AuditView: 'platform.audit.view',
  FloorView: 'monitoring.floor.view',
  ReportsView: 'monitoring.reports.view',
  ReportsExport: 'monitoring.reports.export',
  HealthView: 'monitoring.health.view',
  LayoutsManage: 'monitoring.layouts.manage',
  MachinesManage: 'monitoring.machines.manage',
} as const;
