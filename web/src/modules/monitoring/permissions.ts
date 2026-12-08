/** Machine Monitoring's permissions (declared on the server in MonitoringPermissions). */
export const MonitoringPermissions = {
  FloorView: 'monitoring.floor.view',
  ReportsView: 'monitoring.reports.view',
  ReportsExport: 'monitoring.reports.export',
  HealthView: 'monitoring.health.view',
  LayoutsManage: 'monitoring.layouts.manage',
  MachinesManage: 'monitoring.machines.manage',
} as const;
