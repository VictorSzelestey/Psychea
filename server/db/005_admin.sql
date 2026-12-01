begin;
create table if not exists psypath.admin_edits (
    actor bigint not null references psypath.users on delete cascade,
    operation uuid not null,
    primary key(actor, operation)
);
create table if not exists psypath.inbox (
    id bigint generated always as identity primary key,
    recipient bigint not null references psypath.users on delete cascade,
    message text not null check(length(message) between 1 and 2000)
);
create index if not exists inbox_recipient on psypath.inbox(recipient,id);
insert into psypath.schema_version(version) values (5) on conflict do nothing;
commit;
