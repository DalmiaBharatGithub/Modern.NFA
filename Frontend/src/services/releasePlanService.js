import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';

const mock = appConfig.useMockApi;

/**
 * Release Strategy Allocation (NFA_USER_RELEASE_PLANS) — Administration.
 * Allocate a release strategy (NFA_ROUTING.NR_CODE) to a user for a (document type, budget) combination.
 */
export const releasePlanService = {
  /** Release strategies matching the filter, one row per NR_CODE. params: { businessId, ouId, prgId?, docType?, budget? } */
  strategies: (params) => (mock ? ok([]) : http.get(API.releasePlans.strategies, params)),
  /** Approver levels of one strategy (for the View Approvers cross-check). */
  approvers: (code) => (mock ? ok([]) : http.get(API.releasePlans.approvers(code))),
  /** Users who have the strategy (tab Members). */
  members: (code) => (mock ? ok([]) : http.get(API.releasePlans.members(code))),
  /** Active users of the operating unit who do not have the strategy (tab Available Users). */
  candidates: (code) => (mock ? ok([]) : http.get(API.releasePlans.candidates(code))),
  /** Take the strategy away from a user. */
  removeMember: (code, userId) => (mock ? ok('Removed.') : http.delete(API.releasePlans.member(code, userId))),
  /** Active users by name / e-mail / code. */
  users: (search = '') => (mock ? ok([]) : http.get(API.releasePlans.users, { search })),
  /** Active allocations; userId > 0 filters to one user. */
  allocations: (userId = 0) => (mock ? ok([]) : http.get(API.releasePlans.allocations, { userId })),
  /** Allocate a strategy to a user (document type & budget come from the strategy). Returns a status message. */
  allocate: (code, userId) => (mock ? ok('Allocated.') : http.post(API.releasePlans.allocate, { code, userId })),
  /** Remove (deactivate) an allocation. */
  deallocate: (id) => (mock ? ok('Removed.') : http.delete(API.releasePlans.deallocate(id))),
};
