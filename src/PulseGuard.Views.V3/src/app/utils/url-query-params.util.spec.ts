import { Router, UrlTree } from '@angular/router';
import { vi } from 'vitest';
import { updateUrlQueryParams } from './url-query-params.util';

describe('updateUrlQueryParams', () => {
  let currentParams: Record<string, string | string[]>;
  let router: { url: string; parseUrl: ReturnType<typeof vi.fn>; navigateByUrl: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    currentParams = { keep: 'yes' };
    router = {
      url: '/pulses/p1',
      parseUrl: vi.fn(() => ({ queryParams: { ...currentParams } }) as unknown as UrlTree),
      navigateByUrl: vi.fn().mockResolvedValue(true),
    };
  });

  function navigatedParams(): Record<string, unknown> {
    const tree = router.navigateByUrl.mock.calls[0][0] as { queryParams: Record<string, unknown> };
    return tree.queryParams;
  }

  it('should parse the current url and navigate with replaceUrl by default', () => {
    updateUrlQueryParams(router as unknown as Router, { decimation: '5' });

    expect(router.parseUrl).toHaveBeenCalledWith('/pulses/p1');
    expect(router.navigateByUrl).toHaveBeenCalledWith(expect.anything(), { replaceUrl: true });
  });

  it('should set scalar string values and keep untouched params', () => {
    updateUrlQueryParams(router as unknown as Router, { decimation: '5' });

    expect(navigatedParams()).toEqual({ keep: 'yes', decimation: '5' });
  });

  it('should set string[] values as arrays', () => {
    updateUrlQueryParams(router as unknown as Router, { tags: ['a', 'b'] });

    expect(navigatedParams()).toEqual({ keep: 'yes', tags: ['a', 'b'] });
  });

  it('should delete params whose value is null or undefined', () => {
    currentParams = { keep: 'yes', decimation: '5', percentile: '90' };

    updateUrlQueryParams(router as unknown as Router, { decimation: null, percentile: undefined });

    expect(navigatedParams()).toEqual({ keep: 'yes' });
  });

  it('should merge custom navigation extras over the defaults', () => {
    updateUrlQueryParams(router as unknown as Router, { decimation: '5' }, { replaceUrl: false, skipLocationChange: true });

    expect(router.navigateByUrl).toHaveBeenCalledWith(expect.anything(), {
      replaceUrl: false,
      skipLocationChange: true,
    });
  });
});
