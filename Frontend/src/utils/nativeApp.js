// Bridge to the Android app (Mobile/Android, NativeBridge.java). In a browser there is no bridge and `available` is false.
const bridge = typeof window !== 'undefined' ? window.NfaNative : undefined;

const parse = (json) => { try { return json ? JSON.parse(json) : null; } catch { return null; } };

const toBase64 = (blob) => new Promise((resolve, reject) => {
  const r = new FileReader();
  r.onload = () => resolve(String(r.result).split(',')[1] || '');
  r.onerror = () => reject(new Error('The file could not be read.'));
  r.readAsDataURL(blob);
});

export const nativeApp = {
  available: !!bridge,

  /** Result of a finished sign-in ({ idToken } or { error }), once; null when there is none. */
  takeSsoResult: () => (bridge ? parse(bridge.takeSsoResult()) : null),

  /** Opens the Microsoft sign-in in the browser of the phone and waits for the answer. */
  signIn: ({ authority, clientId, mobileRedirectUri }) => new Promise((resolve, reject) => {
    const done = () => {
      window.removeEventListener('nfa:native-sso', done);
      const r = nativeApp.takeSsoResult();
      if (r?.idToken) resolve(r); else reject(new Error(r?.error || 'Single sign-on failed. Please try again.'));
    };
    window.addEventListener('nfa:native-sso', done);
    bridge.startSso(authority, clientId, mobileRedirectUri);
  }),

  /** Saves the file in Downloads/NFA and opens it. */
  async openFile(blob, fileName) {
    const error = bridge.openFile(fileName, blob.type || 'application/octet-stream', await toBase64(blob));
    if (error) throw new Error(error);
  },

  print: (title) => bridge.print(title || 'NFA'),
};

/** Called once at the start of the app: the Print buttons use the Android print dialog, the Back key closes an open window first. */
export function connectNativeApp() {
  if (!bridge) return;
  window.print = () => nativeApp.print(document.title);
  window.nfaBack = () => {
    const windows = document.querySelectorAll('.nfa-modal');
    if (!windows.length) return false;
    windows[windows.length - 1].querySelector('.btn-close')?.click();
    return true;
  };
}
