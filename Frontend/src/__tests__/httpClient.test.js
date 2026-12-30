import { beforeEach, describe, expect, it } from 'vitest';
import { AxiosError } from 'axios';
import { http, httpClient } from '../services/api/httpClient';

const refuse = (c, status, data) => Promise.reject(new AxiosError('refused', 'ERR_BAD_REQUEST', c, null, { status, data, headers: {}, config: c }));

describe('PUT and DELETE that IIS refuses', () => {
  let calls;
  beforeEach(() => { calls = []; });
  it('is repeated once as POST with the real method in a header', async () => {
    httpClient.defaults.adapter = async (c) => {
      calls.push([c.method, c.headers['X-HTTP-Method-Override'], c.data]);
      return c.method === 'put' ? refuse(c, 405, '<html>405</html>') : { status: 200, headers: {}, config: c, data: { success: true, data: { ok: 1 } } };
    };
    expect(await http.put('/admin/users/5', { lineIds: [3] })).toEqual({ ok: 1 });
    expect(calls).toEqual([['put', undefined, '{"lineIds":[3]}'], ['post', 'PUT', '{"lineIds":[3]}']]);
    await http.put('/admin/users/6', {});   // the next one goes the working way at once
    expect(calls.length).toBe(3);
  });
  it('names the number when the answer has no message of the API', async () => {
    httpClient.defaults.adapter = (c) => refuse(c, 405, '<html/>');
    await expect(http.put('/x', {})).rejects.toThrow('HTTP 405');
    httpClient.defaults.adapter = (c) => refuse(c, 500, { message: 'The user was not saved. Line: …' });
    await expect(http.put('/x', {})).rejects.toThrow('The user was not saved');
  });
});
