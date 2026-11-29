import { CanActivate, ExecutionContext, Inject, Injectable, UnauthorizedException } from "@nestjs/common";
import { verifyToken, type Principal } from "../auth.js";
import type { Config } from "../config.js";
import { CONFIG } from "./tokens.js";

export type AuthedRequest = { headers: Record<string, string | undefined>; principal?: Principal };

/** Accepts the .NET API's JWT (same key, issuer and audience) and puts the principal on the request. */
@Injectable()
export class AuthGuard implements CanActivate {
  constructor(@Inject(CONFIG) private readonly config: Config) {}

  async canActivate(context: ExecutionContext): Promise<boolean> {
    const request = context.switchToHttp().getRequest<AuthedRequest>();
    const header = request.headers["authorization"] ?? "";
    if (!header.startsWith("Bearer ")) throw new UnauthorizedException("Missing bearer token.");
    try {
      request.principal = await verifyToken(header.slice(7), this.config);
      return true;
    } catch (error) {
      throw new UnauthorizedException(error instanceof Error ? error.message : "Invalid token.");
    }
  }
}
