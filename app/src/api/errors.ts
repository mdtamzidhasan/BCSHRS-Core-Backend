import { isAxiosError } from 'axios';

/** The failure bodies of the ASP.NET Core API: {message} (business rule), or a validation problem {title, errors:{Field:[..]}}. */
export interface ApiFailureBody {
  success?: false;
  message?: string;
  title?: string;
  code?: string;
  errors?: Record<string, string[]>;
  data?: unknown;
}

/** Every failure the UI sees — normalised once, in the HTTP client, so screens never parse axios errors. */
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly code: string,
    readonly fieldErrors: Record<string, string> = {},
    readonly data: unknown = undefined,
    readonly retryAfterSeconds: number | null = null,
  ) {
    super(message);
    this.name = 'ApiError';
  }

  get isValidation(): boolean {
    return (this.status === 422 || this.status === 400) && Object.keys(this.fieldErrors).length > 0;
  }

  get isNetwork(): boolean {
    return this.status === 0;
  }

  /** The first message of a field, if the server named one. */
  field(name: string): string | undefined {
    return this.fieldErrors[name];
  }
}

/** Field names of the API (UserName, NewPassword …) as the screens call them (user_name -> username …). */
const FIELD_ALIASES: Record<string, string> = {
  user_name: 'username',
  employee_id: 'employee_id',
  captcha_answer: 'captcha',
  confirm_password: 'password_confirmation',
  accept_terms: 'terms',
  new_password: 'new_password',
  current_password: 'current_password',
};

function fieldName(key: string): string {
  const snake = key.replace(/^\$\./, '').replace(/([a-z0-9])([A-Z])/g, '$1_$2').toLowerCase();

  return FIELD_ALIASES[snake] ?? snake;
}

export function toApiError(error: unknown): ApiError {
  if (error instanceof ApiError) {
    return error;
  }

  if (isAxiosError<ApiFailureBody>(error)) {
    if (!error.response) {
      if (error.code === 'ECONNABORTED' || error.code === 'ETIMEDOUT') {
        return new ApiError('The server took too long to answer. Please try again.', 0, 'TIMEOUT');
      }

      return new ApiError('Cannot reach the server. Check your connection and try again.', 0, 'NETWORK_ERROR');
    }

    const body = error.response.data;
    const status = error.response.status;
    const fieldErrors: Record<string, string> = {};

    for (const [field, messages] of Object.entries(body?.errors ?? {})) {
      if (messages?.length) {
        fieldErrors[fieldName(field)] = messages[0];
      }
    }

    const retryAfter = Number(error.response.headers?.['retry-after']);

    return new ApiError(
      body?.message ?? (status === 429 ? 'Too many requests. Please try again later.' : status === 404 || status === 405 ? 'This feature is not available on the server yet.' : 'Something went wrong. Please try again.'),
      status,
      body?.code ?? 'REQUEST_FAILED',
      fieldErrors,
      body?.data,
      Number.isFinite(retryAfter) && retryAfter > 0 ? retryAfter : null,
    );
  }

  return new ApiError(error instanceof Error ? error.message : 'Unexpected error.', 0, 'UNKNOWN');
}
