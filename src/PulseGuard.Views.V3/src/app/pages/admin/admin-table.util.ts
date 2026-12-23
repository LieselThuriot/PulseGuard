export type SortColumn = 'group' | 'name' | 'id';
export type SortDir = 'asc' | 'desc';

export function getSortIcon(activeCol: SortColumn, activeDir: SortDir, col: SortColumn): string {
  if (activeCol !== col) return 'bi-chevron-expand';
  return activeDir === 'asc' ? 'bi-chevron-up' : 'bi-chevron-down';
}
