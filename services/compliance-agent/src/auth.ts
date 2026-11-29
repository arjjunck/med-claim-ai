import { jwtVerify } from "jose";
import type { Config } from "./config.js";

/** The signed-in user, from the same JWT the .NET API issues (HS256, shared key). */
export interface Principal {
  userId: string;
  organisationId: string;
  /** The raw token, forwarded to the .NET API for policy search. */
  token: string;
}

const NAME_IDENTIFIER = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier";

export async function verifyToken(token: string, config: Pick<Config, "jwtKey" | "jwtIssuer" | "jwtAudience">): Promise<Principal> {
  const { payload } = await jwtVerify(token, new TextEncoder().encode(config.jwtKey), {
    issuer: config.jwtIssuer,
    audience: config.jwtAudience,
    algorithms: ["HS256"],
  });
  const userId = payload[NAME_IDENTIFIER];
  const organisationId = payload["org_id"];
  if (typeof userId !== "string" || typeof organisationId !== "string")
    throw new Error("Token is missing the user or organisation claim; sign in again.");
  return { userId, organisationId, token };
}
