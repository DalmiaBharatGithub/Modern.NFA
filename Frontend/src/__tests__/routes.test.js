import { describe, it, expect } from 'vitest';
import { LEGACY_REDIRECTS, ROUTES } from '../routes/routePaths';

describe('legacy page mapping', () => {
  it('maps every requested ASPX page', () => {
    ['F1311461518131.aspx', 'packingbag.aspx', 'fuelproc.aspx', 'commercialService.aspx', 'CommercialRawMaterial.aspx', 'nfaApproval.aspx', 'mpReview.aspx', 'logs.aspx', 'mentuser.aspx', 'routing.aspx']
      .forEach((p) => expect(LEGACY_REDIRECTS[p.toLowerCase()]).toBeTruthy());
  });
  it('does not include genericID or HR pages', () => {
    expect(LEGACY_REDIRECTS['genericid_maintenance.aspx']).toBeUndefined();
    expect(Object.values(ROUTES).some((r) => /hr|human|generic/i.test(r))).toBe(false);
  });
});
