--
-- PostgreSQL database dump
--

\restrict KacBHfyUdWOAX6zXt7WiL7bUim0GvbFYRIWzOGLwAYjKpBHHY9yHmIcDmxgEre9

-- Dumped from database version 17.11 (Debian 17.11-1.pgdg13+2)
-- Dumped by pg_dump version 17.11 (Debian 17.11-1.pgdg13+2)

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET transaction_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: ben; Type: SCHEMA; Schema: -; Owner: postgres
--

CREATE SCHEMA ben;


ALTER SCHEMA ben OWNER TO postgres;

SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: Beneficiaries; Type: TABLE; Schema: ben; Owner: postgres
--

CREATE TABLE ben."Beneficiaries" (
    "Id" uuid NOT NULL,
    "BeneficiaryNumber" character varying(20) NOT NULL,
    "FullNameAr" character varying(150) NOT NULL COLLATE public.ar_eg_icu,
    "FullNameEn" character varying(150),
    "NationalId" character varying(30),
    "DateOfBirth" date,
    "Phone" character varying(30),
    "SocialStatusId" uuid NOT NULL,
    "CaseTypeId" uuid NOT NULL,
    "HouseholdSize" integer,
    "Address" character varying(300),
    "Notes" character varying(500),
    "RegisteredOn" date NOT NULL,
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone
);


ALTER TABLE ben."Beneficiaries" OWNER TO postgres;

--
-- Name: BeneficiaryNeeds; Type: TABLE; Schema: ben; Owner: postgres
--

CREATE TABLE ben."BeneficiaryNeeds" (
    "Id" uuid NOT NULL,
    "BeneficiaryId" uuid NOT NULL,
    "ProductId" uuid NOT NULL,
    "RequiredQuantity" numeric(18,3) NOT NULL,
    "Frequency" smallint NOT NULL,
    "StartDate" date NOT NULL,
    "EndDate" date,
    "Status" smallint NOT NULL,
    "Notes" character varying(500),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone,
    "CancellationReason" character varying(500)
);


ALTER TABLE ben."BeneficiaryNeeds" OWNER TO postgres;

--
-- Name: CaseTypes; Type: TABLE; Schema: ben; Owner: postgres
--

CREATE TABLE ben."CaseTypes" (
    "Id" uuid NOT NULL,
    "NameAr" character varying(150) NOT NULL COLLATE public.ar_eg_icu,
    "NameEn" character varying(150),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone
);


ALTER TABLE ben."CaseTypes" OWNER TO postgres;

--
-- Name: SocialStatuses; Type: TABLE; Schema: ben; Owner: postgres
--

CREATE TABLE ben."SocialStatuses" (
    "Id" uuid NOT NULL,
    "NameAr" character varying(150) NOT NULL COLLATE public.ar_eg_icu,
    "NameEn" character varying(150),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone
);


ALTER TABLE ben."SocialStatuses" OWNER TO postgres;

--
-- Name: ben_number_seq; Type: SEQUENCE; Schema: ben; Owner: postgres
--

CREATE SEQUENCE ben.ben_number_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


ALTER SEQUENCE ben.ben_number_seq OWNER TO postgres;

--
-- Name: Beneficiaries PK_Beneficiaries; Type: CONSTRAINT; Schema: ben; Owner: postgres
--

ALTER TABLE ONLY ben."Beneficiaries"
    ADD CONSTRAINT "PK_Beneficiaries" PRIMARY KEY ("Id");


--
-- Name: BeneficiaryNeeds PK_BeneficiaryNeeds; Type: CONSTRAINT; Schema: ben; Owner: postgres
--

ALTER TABLE ONLY ben."BeneficiaryNeeds"
    ADD CONSTRAINT "PK_BeneficiaryNeeds" PRIMARY KEY ("Id");


--
-- Name: CaseTypes PK_CaseTypes; Type: CONSTRAINT; Schema: ben; Owner: postgres
--

ALTER TABLE ONLY ben."CaseTypes"
    ADD CONSTRAINT "PK_CaseTypes" PRIMARY KEY ("Id");


--
-- Name: SocialStatuses PK_SocialStatuses; Type: CONSTRAINT; Schema: ben; Owner: postgres
--

ALTER TABLE ONLY ben."SocialStatuses"
    ADD CONSTRAINT "PK_SocialStatuses" PRIMARY KEY ("Id");


--
-- Name: IX_Beneficiaries_CaseTypeId; Type: INDEX; Schema: ben; Owner: postgres
--

CREATE INDEX "IX_Beneficiaries_CaseTypeId" ON ben."Beneficiaries" USING btree ("CaseTypeId");


--
-- Name: IX_Beneficiaries_NationalId_Search; Type: INDEX; Schema: ben; Owner: postgres
--

CREATE INDEX "IX_Beneficiaries_NationalId_Search" ON ben."Beneficiaries" USING btree ("NationalId");


--
-- Name: IX_Beneficiaries_SocialStatusId; Type: INDEX; Schema: ben; Owner: postgres
--

CREATE INDEX "IX_Beneficiaries_SocialStatusId" ON ben."Beneficiaries" USING btree ("SocialStatusId");


--
-- Name: IX_BeneficiaryNeeds_BeneficiaryId_ProductId; Type: INDEX; Schema: ben; Owner: postgres
--

CREATE INDEX "IX_BeneficiaryNeeds_BeneficiaryId_ProductId" ON ben."BeneficiaryNeeds" USING btree ("BeneficiaryId", "ProductId");


--
-- Name: IX_BeneficiaryNeeds_ProductId; Type: INDEX; Schema: ben; Owner: postgres
--

CREATE INDEX "IX_BeneficiaryNeeds_ProductId" ON ben."BeneficiaryNeeds" USING btree ("ProductId");


--
-- Name: UX_Beneficiaries_NationalId; Type: INDEX; Schema: ben; Owner: postgres
--

CREATE UNIQUE INDEX "UX_Beneficiaries_NationalId" ON ben."Beneficiaries" USING btree ("NationalId") WHERE (("NationalId" IS NOT NULL) AND "IsActive");


--
-- Name: UX_Beneficiaries_Number; Type: INDEX; Schema: ben; Owner: postgres
--

CREATE UNIQUE INDEX "UX_Beneficiaries_Number" ON ben."Beneficiaries" USING btree ("BeneficiaryNumber");


--
-- Name: Beneficiaries FK_Beneficiaries_CaseTypes_CaseTypeId; Type: FK CONSTRAINT; Schema: ben; Owner: postgres
--

ALTER TABLE ONLY ben."Beneficiaries"
    ADD CONSTRAINT "FK_Beneficiaries_CaseTypes_CaseTypeId" FOREIGN KEY ("CaseTypeId") REFERENCES ben."CaseTypes"("Id") ON DELETE RESTRICT;


--
-- Name: Beneficiaries FK_Beneficiaries_SocialStatuses_SocialStatusId; Type: FK CONSTRAINT; Schema: ben; Owner: postgres
--

ALTER TABLE ONLY ben."Beneficiaries"
    ADD CONSTRAINT "FK_Beneficiaries_SocialStatuses_SocialStatusId" FOREIGN KEY ("SocialStatusId") REFERENCES ben."SocialStatuses"("Id") ON DELETE RESTRICT;


--
-- Name: BeneficiaryNeeds FK_BeneficiaryNeeds_Beneficiaries_BeneficiaryId; Type: FK CONSTRAINT; Schema: ben; Owner: postgres
--

ALTER TABLE ONLY ben."BeneficiaryNeeds"
    ADD CONSTRAINT "FK_BeneficiaryNeeds_Beneficiaries_BeneficiaryId" FOREIGN KEY ("BeneficiaryId") REFERENCES ben."Beneficiaries"("Id") ON DELETE RESTRICT;


--
-- PostgreSQL database dump complete
--

\unrestrict KacBHfyUdWOAX6zXt7WiL7bUim0GvbFYRIWzOGLwAYjKpBHHY9yHmIcDmxgEre9

