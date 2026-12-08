-- Run once during the 1.9.4 maintenance window, after downloading the database backup.
begin;

lock table psypath.lesson_results in share row exclusive mode;
lock table psypath.progress in share row exclusive mode;

do $$
begin
    if exists (select 1 from psypath.schema_version where version = 7) then
        raise notice 'Lesson progress reset for 1.9.4 already applied';
        return;
    end if;

    update psypath.progress as p
    set rating = 100, answered = 0, correct = 0,
        lesson_progress_version = lesson_progress_version + 1,
        data = (p.data - array(select key from jsonb_object_keys(p.data) as k(key)
            where lower(key) in ('done', 'mistakes', 'perfectlessons', 'islands', 'islandsshown',
                                 'dailylessons', 'dailyperfect', 'dailydone', 'achievements',
                                 'rating', 'answered', 'correct', 'lessonprogressversion', 'adminrevision')))
            || jsonb_build_object(
                'Rating', 100, 'AdminRevision', clock_timestamp()::text,
                'Achievements', case when jsonb_typeof(fields.achievements) = 'array'
                    then fields.achievements - array['first', 'perfect', 'ten', 'lv3', 'lv5'] else '[]'::jsonb end,
                'DailyDone', case when jsonb_typeof(fields.daily_done) = 'array'
                    then fields.daily_done - array['lessons2', 'perfect'] else '[]'::jsonb end),
        updated_at = clock_timestamp()
    from (select user_id,
                coalesce(data->'Achievements', data->'achievements') as achievements,
                coalesce(data->'DailyDone', data->'dailyDone', data->'dailydone') as daily_done
          from psypath.progress) as fields
    where fields.user_id = p.user_id;
    delete from psypath.lesson_results;
    insert into psypath.schema_version(version) values (7);
end $$;

commit;
