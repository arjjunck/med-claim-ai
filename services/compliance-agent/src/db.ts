import { Pool, type PoolClient } from "pg";

/**
 * Every query runs inside a transaction as the tenant, the same mechanism the .NET API uses:
 *   SET LOCAL ROLE mediclaim_tenant            -- a role that does not bypass row-level security
 *   set_config('app.current_tenant', org, true) -- read by the RLS policies
 * LOCAL means both reset at COMMIT/ROLLBACK, so a pooled connection never carries a tenant over.
 */
export class Database {
  constructor(private readonly pool: Pool) {}

  static connect(connectionString: string | undefined): Database {
    return new Database(new Pool({ connectionString, max: 10 }));
  }

  async withTenant<T>(organisationId: string, work: (client: PoolClient) => Promise<T>): Promise<T> {
    const client = await this.pool.connect();
    try {
      await client.query("BEGIN");
      await client.query("SET LOCAL ROLE mediclaim_tenant");
      await client.query("SELECT set_config('app.current_tenant', $1, true)", [organisationId]);
      const result = await work(client);
      await client.query("COMMIT");
      return result;
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally {
      client.release();
    }
  }

  async close(): Promise<void> {
    await this.pool.end();
  }
}
