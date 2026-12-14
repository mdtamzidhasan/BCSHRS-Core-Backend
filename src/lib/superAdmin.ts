import { useQuery } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'

/**
 * Audit logging L6: is the signed-in admin a super admin (an active row on the "Create Super Admin" page)? GET /api/admin/activity-log/access -> { superAdmin }.
 * Only the sidebar item and the page gate use it; the API itself refuses everyone else (403), so this is never the real protection.
 */
export function useSuperAdmin() {
  const q = useQuery({
    queryKey: ['super-admin-access'],
    queryFn: async () => (await adminApi.get<{ superAdmin: boolean }>('/api/admin/activity-log/access')).data.superAdmin,
    staleTime: 60_000,
    retry: false,
  })
  return { superAdmin: q.data === true, loading: q.isLoading }
}
