import { ArgumentsHost, Catch, HttpException } from "@nestjs/common";
import { BaseExceptionFilter } from "@nestjs/core";
import * as Sentry from "@sentry/node";

/** Reports unexpected errors (not 4xx HttpExceptions) to Sentry, then lets Nest respond as usual. */
@Catch()
export class SentryFilter extends BaseExceptionFilter {
  override catch(exception: unknown, host: ArgumentsHost) {
    if (!(exception instanceof HttpException) || exception.getStatus() >= 500) Sentry.captureException(exception);
    super.catch(exception, host);
  }
}
