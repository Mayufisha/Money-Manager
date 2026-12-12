begin;

-- Require an AAL2 session for financial backup, payment state, and statement access.
-- Keep these policies restrictive so they are combined with the owner policies.
create policy "Require MFA for user backups"
on public.user_backups as restrictive for all
to authenticated
using ((select auth.jwt() ->> 'aal') = 'aal2')
with check ((select auth.jwt() ->> 'aal') = 'aal2');

create policy "Require MFA for payment accounts"
on public.payment_accounts as restrictive for all
to authenticated
using ((select auth.jwt() ->> 'aal') = 'aal2')
with check ((select auth.jwt() ->> 'aal') = 'aal2');

create policy "Require MFA for payment requests"
on public.payment_requests as restrictive for all
to authenticated
using ((select auth.jwt() ->> 'aal') = 'aal2')
with check ((select auth.jwt() ->> 'aal') = 'aal2');

create policy "Require MFA for statements"
on storage.objects as restrictive for all
to authenticated
using (
    bucket_id = 'statements'
    and (select auth.jwt() ->> 'aal') = 'aal2'
)
with check (
    bucket_id = 'statements'
    and (select auth.jwt() ->> 'aal') = 'aal2'
);

commit;
