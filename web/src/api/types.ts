export type MachineStatus = 'running' | 'warning' | 'stopped' | 'idle' | 'offline';

export interface Branding {
  productName: string;
  customer: { name: string; shortName: string; site: string; department: string; primaryColor: string; logoUrl: string | null };
  vendor: { name: string; legalSuffix: string; fullName: string; website: string; supportEmail: string; logoUrl: string | null };
  hiddenPages?: string[];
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
  ProductionView: 'production.view',
  DowntimeEdit: 'production.downtime.edit',
  OrdersManage: 'production.orders.manage',
  IntegrationManage: 'production.integration.manage',
  ChecksFill: 'production.checks.fill',
  RejectsEnter: 'production.rejects.enter',
} as const;

// ---------------- Production module

/** Minutes and parts; ratios are 0–1 and null when there is nothing to measure. */
export interface OeeFigures {
  elapsedMinutes: number;
  breakMinutes: number;
  plannedStopMinutes: number;
  plannedMinutes: number;
  runMinutes: number;
  stoppedMinutes: number;
  idleMinutes: number;
  offlineMinutes: number;
  good: number;
  reject: number;
  idealMinutes: number;
  idealGoodMinutes: number;
  targetParts: number;
  total: number;
  availability: number | null;
  performance: number | null;
  quality: number | null;
  oee: number | null;
  downtimeMinutes: number;
}

export type MachineKind = 'cnc' | 'conventional';
export interface MachineInfo { machineId: string; machineNumber: number; displayName: string; kind: MachineKind; process: string; model: string | null; signalSource: string | null; workCenter: string | null }
export interface ShiftInfo { date: string; code: string; name: string; startUtc: string; endUtc: string; breakStartUtc: string; breakEndUtc: string }
export interface OrderBrief { orderNumber: string; material: string; materialDescription: string; plannedQuantity: number; produced: number; standardCycleSeconds: number; actualStartUtc: string | null; cycleSource: CycleSource }
export interface LiveMachine { machine: MachineInfo; status: MachineStatus; statusSinceUtc: string | null; order: OrderBrief | null; figures: OeeFigures; untaggedStops: number }
export interface HourPoint { startUtc: string; endUtc: string; actual: number; target: number; runMinutes: number; plannedMinutes: number }
export interface ReasonTotal { code: string; name: string; category: string; color: string; isPlanned: boolean; minutes: number; count: number }
export interface LiveResponse { shift: ShiftInfo | null; nowUtc: string; totals: OeeFigures; hours: HourPoint[]; machines: LiveMachine[]; reasons: ReasonTotal[]; untaggedStops: number }
export interface FiguresRow { key: string; label: string; figures: OeeFigures }
export interface OeeResponse { from: string; to: string; shift: string | null; summary: OeeFigures; previous: OeeFigures; machines: { machine: MachineInfo; figures: OeeFigures }[]; days: FiguresRow[]; shifts: FiguresRow[]; kinds: FiguresRow[]; reasons: ReasonTotal[] }
export interface StopRow {
  machineId: string; displayName: string; kind: MachineKind; startUtc: string; endUtc: string; minutes: number; ongoing: boolean; shiftCode: string | null;
  reasonCode: string | null; reasonName: string | null; category: string | null; isPlanned: boolean; comment: string | null; enteredBy: string | null; orderNumber: string | null;
}
export interface DowntimeResponse {
  from: string; to: string; shift: string | null; stops: StopRow[]; reasons: ReasonTotal[]; categories: ReasonTotal[];
  machines: { machineId: string; displayName: string; minutes: number; count: number; untagged: number }[];
  stoppedMinutes: number; idleMinutes: number; offlineMinutes: number; untagged: number;
}
export interface MachineDetail { machine: MachineInfo; status: MachineStatus; statusSinceUtc: string | null; shift: ShiftInfo | null; figures: OeeFigures; order: OrderBrief | null; hours: HourPoint[]; stops: StopRow[]; nextOrders: OrderBrief[] }
export interface Reason { code: string; name: string; category: string; isPlanned: boolean; color: string; localName?: string | null }
export interface ProductionReference { shifts: { code: string; name: string; startMinute: number; durationMinutes: number; breakOffsetMinutes: number; breakMinutes: number }[]; reasons: Reason[]; reasonThresholdMinutes: number }
export type OrderStatus = 'released' | 'running' | 'completed';
export interface OrderRow {
  orderNumber: string; operation: string; material: string; materialDescription: string; workCenter: string; machineId: string | null; machineName: string | null;
  plannedQuantity: number; unit: string; standardCycleSeconds: number; plannedStartUtc: string; plannedEndUtc: string; status: OrderStatus;
  actualStartUtc: string | null; actualEndUtc: string | null; produced: number; good: number; reject: number; confirmedYield: number; confirmedScrap: number; syncedUtc: string;
  expectedMinutes: number | null; actualRunMinutes: number | null; cycleSource: CycleSource;
}
export interface IntegrationRun { id: number; kind: string; trigger: string; startedUtc: string; finishedUtc: string | null; status: string; items: number; message: string | null }
export interface ConfirmationRow {
  id: number; orderNumber: string; operation: string; workCenter: string; machineName: string | null; fromUtc: string; toUtc: string; yield: number; scrap: number;
  runMinutes: number; downtimeMinutes: number; finalConfirmation: boolean; status: 'queued' | 'posted' | 'failed'; sapReference: string | null; message: string | null; attempts: number; postedUtc: string | null;
}
export interface IntegrationStatus {
  connection: { enabled: boolean; systemName: string; plant: string; client: string; host: string; user: string; orderSyncMinutes: number; confirmationMinutes: number; apis: { name: string; path: string; direction: string }[] };
  stats: { orders: number; released: number; running: number; posted: number; pending: number; workCenters: number };
  runs: IntegrationRun[];
  confirmations: ConfirmationRow[];
}

// ---------------- Check sheets

export interface CheckItemDto { id: string; text: string; kind: 'ok' | 'number'; method: string | null; unit: string | null; nominal: number | null; lower: number | null; upper: number | null; localText?: string | null }
export interface CheckTemplateDto { id: string; code: string; name: string; description: string | null; frequency: 'shift' | 'interval'; intervalMinutes: number; graceMinutes: number; processes: string[]; items: CheckItemDto[]; localName?: string | null }
export type SlotStatus = 'done' | 'late' | 'missed' | 'overdue' | 'due' | 'upcoming';
export interface SlotRow { templateId: string; templateName: string; slotKey: string; index: number; opensUtc: string; dueUtc: string; status: SlotStatus; entryId: number | null; submittedUtc: string | null; submittedBy: string | null; failedItems: number | null }
export interface MachineChecks { machine: MachineInfo; slots: SlotRow[] }
export interface CheckTodayResponse { shift: ShiftInfo | null; nowUtc: string; templates: CheckTemplateDto[]; machines: MachineChecks[]; counts: { due: number; overdue: number; done: number; failed: number; upcoming: number } }
export interface CheckResultDto { itemId: string; text: string; kind: 'ok' | 'number'; method: string | null; unit: string | null; nominal: number | null; lower: number | null; upper: number | null; ok: boolean; value: number | null }
export interface CheckEntryDto { id: number; templateId: string; templateName: string; machineId: string; machineName: string; slotKey: string; index: number; shiftDate: string; shiftCode: string; opensUtc: string; dueUtc: string; submittedUtc: string; submittedBy: string; late: boolean; failedItems: number; orderNumber: string | null; remarks: string | null; results: CheckResultDto[] }
export interface CheckStatRow { key: string; label: string; expected: number; onTime: number; late: number; missed: number; failed: number; compliance: number | null; completion: number | null }
export interface FailedItemRow { itemId: string; text: string; templateName: string; notOk: number; checked: number }
export interface MeasurementRow { itemId: string; text: string; templateName: string; unit: string | null; nominal: number | null; lower: number | null; upper: number | null; n: number; mean: number | null; min: number | null; max: number | null; stdDev: number | null; cpk: number | null; outOfLimits: number }
export interface CheckLogRow { entryId: number | null; machineId: string; machineName: string; templateId: string; templateName: string; shiftDate: string; shiftCode: string; index: number; opensUtc: string; dueUtc: string; submittedUtc: string | null; submittedBy: string | null; status: SlotStatus; failedItems: number; remarks: string | null }
export interface CheckReportResponse { from: string; to: string; shift: string | null; templateId: string | null; summary: CheckStatRow; open: number; templates: CheckStatRow[]; machines: CheckStatRow[]; days: CheckStatRow[]; shifts: CheckStatRow[]; failedItems: FailedItemRow[]; measurements: MeasurementRow[]; log: CheckLogRow[]; allTemplates: CheckTemplateDto[] }
export interface TrendPoint { submittedUtc: string; machineId: string; machineName: string; value: number; ok: boolean; entryId: number }
export interface TrendResponse { item: CheckItemDto; templateName: string; points: TrendPoint[] }

// ---------------- Jobs, rejections, operators, cycle times

export type CycleSource = 'component' | 'routing' | 'machine';
export interface RejectReasonDto { code: string; name: string; category: string; localName?: string | null }
export interface OperatorOn { name: string; userId: string | null; signedOnUtc: string }
export interface JobOrder { orderNumber: string; material: string; description: string; made: number; rejected: number; cycleSeconds: number; cycleSource: CycleSource; running: boolean }
export interface RejectionRow { id: number; machineId: string; machineName: string; orderNumber: string | null; material: string | null; shiftDate: string; shiftCode: string; attributedUtc: string; quantity: number; reasonCode: string; reasonName: string; category: string; disposition: 'scrap' | 'rework'; remarks: string | null; enteredBy: string; enteredUtc: string; mine: boolean }
export interface ComponentOption { material: string; description: string; cycleSeconds: number }
export interface JobMachine { machine: MachineInfo; operators: OperatorOn[]; orders: JobOrder[]; previousOrders: JobOrder[]; shift: OeeFigures; rejections: RejectionRow[]; components: ComponentOption[] }
export interface JobsTodayResponse { shift: ShiftInfo | null; previous: ShiftInfo | null; nowUtc: string; machines: JobMachine[]; reasons: RejectReasonDto[] }
export interface OperatorFigures { operator: string; shifts: number; machines: string[]; figures: OeeFigures; untagged: number }
export interface OperatorWindowRow { operator: string; machineId: string; machineName: string; shiftDate: string; shiftCode: string; fromUtc: string; toUtc: string; orders: string[]; figures: OeeFigures; untagged: number; rejected: number }
export interface RejectTotal { key: string; label: string; sub: string | null; quantity: number; entries: number }
export interface OperatorReportResponse { from: string; to: string; shift: string | null; operators: OperatorFigures[]; windows: OperatorWindowRow[]; total: OeeFigures; byReason: RejectTotal[]; byComponent: RejectTotal[]; byMachine: RejectTotal[]; rejections: RejectionRow[] }
export interface ComponentRow { material: string; description: string; cycleSeconds: number; updatedUtc: string; updatedBy: string }
export interface MachineCycles { machine: MachineInfo; defaultCycleSeconds: number; components: ComponentRow[] }
export interface CycleTimesResponse { machines: MachineCycles[]; materials: { material: string; description: string }[] }
