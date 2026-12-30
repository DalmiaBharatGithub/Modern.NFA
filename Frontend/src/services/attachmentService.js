import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail, delay } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import { fileSizeMb } from '../utils/formatters';
import { nativeApp } from '../utils/nativeApp';

const mock = appConfig.useMockApi;
let id = 9100;

export const attachmentService = {
  /** Discard the user's staged (un-linked) uploads so a new NFA starts with a clean attachment tab. */
  discardPending: () => { if (mock) { db.attachments.splice(0, db.attachments.length, ...db.attachments.filter((a) => a.documentNo)); return ok(true); } return http.delete(API.attachments.discardPending); },

  /** Attachments for an NFA, or the current user's un-linked uploads when documentNo is empty. */
  list: (documentNo) => {
    if (!mock) return documentNo ? http.get(API.attachments.list(documentNo)) : http.get(API.attachments.listTemp);
    return ok(db.attachments.filter((a) => (documentNo ? a.documentNo === documentNo : !a.documentNo)));
  },

  upload: async ({ file, description, documentNo }, onProgress) => {
    if (!mock) {
      const fd = new FormData();
      fd.append('file', file);
      fd.append('description', description);
      fd.append('documentNo', documentNo || '');
      return http.upload(API.attachments.upload, fd, onProgress);
    }
    for (const p of [20, 55, 85, 100]) { onProgress?.(p); await delay(120); }
    const rows = db.attachments.filter((a) => a.documentNo === (documentNo || undefined) || (!documentNo && !a.documentNo));
    const row = { id: ++id, documentNo: documentNo || undefined, serial: rows.length + 1, description, fileName: file.name, createdBy: 'SANTOSH DASH', createdOn: new Date().toISOString(), sizeMb: fileSizeMb(file.size) };
    db.attachments.push(row);
    return ok(row, 50);
  },

  download: async (attachment) => {
    let blob;
    if (mock) { await delay(200); blob = new Blob([`Demo file: ${attachment.fileName}`], { type: 'text/plain' }); }
    else blob = await http.download(API.attachments.download(attachment.id));
    if (nativeApp.available) { await nativeApp.openFile(blob, attachment.fileName); return; }
    const url = URL.createObjectURL(blob);
    const a = Object.assign(document.createElement('a'), { href: url, download: attachment.fileName });
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  },

  remove: (attachmentId) => {
    if (!mock) return http.delete(API.attachments.remove(attachmentId));
    const i = db.attachments.findIndex((a) => a.id === attachmentId);
    if (i < 0) return fail(404, 'Attachment not found.');
    db.attachments.splice(i, 1);
    return ok(true);
  },
};
