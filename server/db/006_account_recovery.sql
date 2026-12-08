begin;

alter table psypath.users add column if not exists session_version bigint not null default 0;
alter table psypath.progress add column if not exists lesson_progress_version bigint not null default 0;

create table if not exists psypath.password_resets (
    user_id bigint primary key references psypath.users on delete cascade,
    code_hash bytea not null,
    issued_at timestamptz not null,
    expires_at timestamptz not null,
    failed_attempts int not null default 0,
    used_at timestamptz
);

do $$
begin
    if to_regrole('psypath_app') is not null then
        grant select, insert, update on psypath.password_resets to psypath_app;
    end if;
end $$;

insert into psypath.schema_version(version) values (6) on conflict do nothing;
commit;
