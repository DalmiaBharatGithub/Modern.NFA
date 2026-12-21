// Indian numbering (Lacs/Crores) – identical algorithm to numberToWordsIndian() in F1311461518131.aspx.
const a = ['', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine', 'Ten', 'Eleven', 'Twelve',
  'Thirteen', 'Fourteen', 'Fifteen', 'Sixteen', 'Seventeen', 'Eighteen', 'Nineteen'];
const b = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety'];

export function numberToWordsIndian(n) {
  n = Math.floor(Number(n));
  if (!Number.isFinite(n) || n < 0) return '';
  if (n === 0) return 'Zero';
  const inWords = (x) => {
    if (x < 20) return a[x];
    if (x < 100) return b[Math.floor(x / 10)] + (x % 10 ? ' ' + a[x % 10] : '');
    if (x < 1000) return a[Math.floor(x / 100)] + ' Hundred' + (x % 100 ? ' ' + inWords(x % 100) : '');
    if (x < 100000) return inWords(Math.floor(x / 1000)) + ' Thousand' + (x % 1000 ? ' ' + inWords(x % 1000) : '');
    if (x < 10000000) return inWords(Math.floor(x / 100000)) + ' Lacs' + (x % 100000 ? ' ' + inWords(x % 100000) : '');
    return inWords(Math.floor(x / 10000000)) + ' Crores' + (x % 10000000 ? ' ' + inWords(x % 10000000) : '');
  };
  return inWords(n).trim();
}

/** Converts an amount entered in Lacs (₹) to words, e.g. "12.5" -> "Twelve Lacs Fifty Thousand Only". */
export function lakhAmountToWords(raw) {
  const v = String(raw ?? '').trim();
  if (!v) return '';
  const lacs = parseFloat(v);
  if (Number.isNaN(lacs)) return '';
  return numberToWordsIndian(Math.round(lacs * 100000)) + ' Only';
}
