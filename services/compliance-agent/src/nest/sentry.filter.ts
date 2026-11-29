import { ArgumentsHost, Catch, HttpException } from "@nestjs/common";
import { BaseExceptionFilter } from "@nestjs/core";
import * as Sentry from "@sentry/node";
import { LlmRateLimitError } from "../agent/llm.js";

/**
 * Upstream rate limiting becomes 503 + Retry-After (temporary; the client should wait and retry) and is
 * not reported to Sentry. Other unexpected errors (not 4xx HttpExceptions) go to Sentry, then Nest
 * responds as usual.
 */
@Catch()
export class SentryFilter extends BaseExceptionFilter {
  override catch(exception: unknown, host: ArgumentsHost) {
    if (exception instanceof LlmRateLimitError && host.getType() === "http") {
      const response = host.switchToHttp().getResponse<{ setHeader(name: string, value: string): void; status(code: number): { json(body: unknown): void } }>();
      response.setHeader("Retry-After", String(exception.retryAfterSeconds));
      response.status(503).json({ statusCode: 503, message: "The language model is rate limited; retry later.", retryAfterSeconds: exception.retryAfterSeconds });
      return;
    }
    if (!(exception instanceof HttpException) || exception.getStatus() >= 500) Sentry.captureException(exception);
    super.catch(exception, host);
  }
}
