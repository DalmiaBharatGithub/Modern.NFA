// Demo data for Master Maintenance, user groups and release strategy history (mock mode only).
import * as db from './mockDb';

export const lines = [
  { code: 1, ouId: db.operatingUnits[0].code, description: 'Kiln Line 1', active: 1 },
  { code: 2, ouId: db.operatingUnits[0].code, description: 'Kiln Line 2', active: 1 },
  { code: 3, ouId: db.operatingUnits[0].code, description: 'Packing Line (old)', active: 2 },
  { code: 4, ouId: db.operatingUnits[1 % db.operatingUnits.length].code, description: 'Cement Mill 1', active: 1 },
];
export const designationStatus = {}; // code -> 2 when disabled

export const groups = [
  { code: 1, name: 'MDM', description: 'Master Data Management – only members can open Master Maintenance, Release Strategy and User Maintenance', active: 1, system: true },
  { code: 2, name: 'Initiators', description: 'Raise General and Commercial NFAs', active: 1, system: false },
];
export const groupMembers = { 1: db.userMaster.slice(0, 2).map((u) => u.userId), 2: db.userMaster.slice(2, 6).map((u) => u.userId) };
export const groupForms = { 1: ['masters', 'routing', 'mentuser'], 2: ['mfgCapex', 'mfgOpex', 'packingBag', 'fuelproc'] };
export const restrictedForms = { masters: 'MDM', routing: 'MDM', mentuser: 'MDM' };

export const userLines = {};  // userId -> [line codes]
export const userIndividual = {}; // userId -> { form: 1 | 2 }

export const forms = [
  { form: 'mfgCapex', menu: 'Manufacturing (Capex)', description: 'General NFA - CAPEX' },
  { form: 'mfgOpex', menu: 'Manufacturing (Opex)', description: 'General NFA - OPEX' },
  { form: 'packingBag', menu: 'Packing Bag', description: 'Commercial NFA - Packing Bag' },
  { form: 'fuelproc', menu: 'Fuel & Coal', description: 'Commercial NFA - Fuel & Coal' },
  { form: 'commercialService', menu: 'Commercial - Service', description: 'Commercial service NFA' },
  { form: 'CommercialRawMaterial', menu: 'Commercial - Raw Material', description: 'Raw material NFA' },
  { form: 'nfaApproval', menu: 'NFA Approval', description: 'Approve NFAs' },
  { form: 'mpReview', menu: 'Peer Review', description: 'Peer review' },
  { form: 'logs', menu: 'NFA Logs', description: 'NFA logs report' },
  { form: 'mentuser', menu: 'Administration - User Maintenance', description: 'User master and menu authorisation' },
  { form: 'routing', menu: 'Administration - Release Strategy', description: 'Release strategy (routing) maintenance' },
  { form: 'masters', menu: 'Administration - Master Maintenance', description: 'Designation and Line masters' },
];

export const groupsOf = (userId) => groups.filter((g) => (groupMembers[g.code] || []).includes(Number(userId)));
