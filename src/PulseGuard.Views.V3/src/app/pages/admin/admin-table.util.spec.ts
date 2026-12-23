import { getSortIcon } from './admin-table.util';

describe('getSortIcon', () => {
  it('returns neutral expand icon when column is not active', () => {
    expect(getSortIcon('group', 'asc', 'name')).toBe('bi-chevron-expand');
    expect(getSortIcon('group', 'desc', 'id')).toBe('bi-chevron-expand');
  });

  it('returns chevron-up when column is active and ascending', () => {
    expect(getSortIcon('group', 'asc', 'group')).toBe('bi-chevron-up');
    expect(getSortIcon('name', 'asc', 'name')).toBe('bi-chevron-up');
  });

  it('returns chevron-down when column is active and descending', () => {
    expect(getSortIcon('group', 'desc', 'group')).toBe('bi-chevron-down');
    expect(getSortIcon('id', 'desc', 'id')).toBe('bi-chevron-down');
  });
});
