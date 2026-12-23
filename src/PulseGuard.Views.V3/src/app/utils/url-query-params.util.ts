import { NavigationBehaviorOptions, Router } from '@angular/router';

export type QueryParamValue = string | string[] | null | undefined;

export function updateUrlQueryParams(
  router: Router,
  updates: Record<string, QueryParamValue>,
  extras?: NavigationBehaviorOptions,
): void {
  const urlTree = router.parseUrl(router.url);
  for (const [key, value] of Object.entries(updates)) {
    if (value === null || value === undefined) {
      delete urlTree.queryParams[key];
    } else {
      urlTree.queryParams[key] = value;
    }
  }
  router.navigateByUrl(urlTree, { replaceUrl: true, ...extras });
}
