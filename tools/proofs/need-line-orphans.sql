-- RVF (H5): documents in other modules that point at a need line that no longer exists (read-only; no repair - BR-007).
select 'lending' as kind, l."Number", l."Status", l."NeedLineId" from inv."Lendings" l
 where l."NeedLineId" is not null and not exists (select 1 from ben."NeedLines" n where n."Id" = l."NeedLineId")
union all
select 'sponsorship', s."Number", s."Status", s."NeedLineId" from fin."Sponsorships" s
 where s."NeedLineId" is not null and not exists (select 1 from ben."NeedLines" n where n."Id" = s."NeedLineId")
order by 1, 2;
