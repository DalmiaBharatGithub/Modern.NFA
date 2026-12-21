/** Normalised error thrown by every service call. `message` is always user-friendly. */
export class ApiError extends Error {
  constructor({ status = 0, message = 'Something went wrong. Please try again.', errors = null, correlationId = null } = {}) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.errors = errors;
    this.correlationId = correlationId;
  }
}

const FRIENDLY = {
  0: 'Unable to reach the server. Please check your network connection.',
  400: 'The request was not valid. Please check the input and try again.',
  401: 'Your session has expired. Please sign in again.',
  403: 'You do not have authorisation for this action. Please contact the administrator.',
  404: 'The requested record was not found.',
  409: 'The record was changed by someone else. Please reload and try again.',
  422: 'Please correct the highlighted fields and try again.',
  429: 'Too many requests. Please wait a moment and try again.',
  500: 'System encountered some error, please try again.',
  503: 'The service is temporarily unavailable. Please try again shortly.',
};
export const friendlyMessage = (status) => FRIENDLY[status] || FRIENDLY[500];
