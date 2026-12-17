import { corsHeaders, errorResponse, jsonResponse } from '../_shared/http.ts'
import { createAdminClient, requireUser } from '../_shared/supabase.ts'

Deno.serve(async (req) => {
  if (req.method === 'OPTIONS') return new Response('ok', { headers: corsHeaders })
  if (req.method !== 'POST') return jsonResponse({ message: 'Method not allowed.' }, 405)

  try {
    const user = await requireUser(req)
    const admin = createAdminClient()
    const bucket = admin.storage.from('statements')
    let offset = 0

    while (true) {
      const { data, error } = await bucket.list(user.id, { limit: 1000, offset })
      if (error) throw error
      const names = (data ?? [])
        .map((entry) => entry.name)
        .filter((name): name is string => Boolean(name))
        .map((name) => `${user.id}/${name}`)

      if (names.length > 0) {
        const { error: removeError } = await bucket.remove(names)
        if (removeError) throw removeError
      }
      if (!data || data.length < 1000) break
      offset += data.length
    }

    const { error: deleteError } = await admin.auth.admin.deleteUser(user.id)
    if (deleteError) throw deleteError
    return jsonResponse({ deleted: true })
  } catch (error) {
    return errorResponse(error, 500, 'Account deletion could not be completed.')
  }
})
