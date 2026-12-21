import { ApiError } from '../services/api/ApiError';

/** Simulates network latency so loaders/spinners are visible in demo mode. */
export const delay = (ms = 350) => new Promise((r) => setTimeout(r, ms + Math.random() * 200));
export const ok = async (data, ms) => { await delay(ms); return structuredClone(data); };
export const fail = async (status, message, ms) => { await delay(ms); throw new ApiError({ status, message }); };
