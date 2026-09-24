--
-- PostgreSQL database dump
--

\restrict dBN8IbQ9ldLEeqP4KScnaaE6Vgu7AoRs0bZIz6YFFYCPXhXPXz1PKwvCycSQX0O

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
-- Name: sup; Type: SCHEMA; Schema: -; Owner: postgres
--

CREATE SCHEMA sup;


ALTER SCHEMA sup OWNER TO postgres;

SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: SupplierProducts; Type: TABLE; Schema: sup; Owner: postgres
--

CREATE TABLE sup."SupplierProducts" (
    "Id" uuid NOT NULL,
    "SupplierId" uuid NOT NULL,
    "ProductId" uuid NOT NULL,
    "SupplierSku" character varying(50),
    "LastKnownUnitValue" numeric(18,2),
    "IsPreferred" boolean NOT NULL,
    "Notes" character varying(500),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone
);


ALTER TABLE sup."SupplierProducts" OWNER TO postgres;

--
-- Name: Suppliers; Type: TABLE; Schema: sup; Owner: postgres
--

CREATE TABLE sup."Suppliers" (
    "Id" uuid NOT NULL,
    "NameAr" character varying(150) NOT NULL COLLATE public.ar_eg_icu,
    "NameEn" character varying(150),
    "SupplierType" smallint NOT NULL,
    "Phone" character varying(30),
    "Email" character varying(200),
    "Address" character varying(300),
    "ContactPerson" character varying(150),
    "TaxNumber" character varying(50),
    "Notes" character varying(500),
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone
);


ALTER TABLE sup."Suppliers" OWNER TO postgres;

--
-- Name: SupplierProducts PK_SupplierProducts; Type: CONSTRAINT; Schema: sup; Owner: postgres
--

ALTER TABLE ONLY sup."SupplierProducts"
    ADD CONSTRAINT "PK_SupplierProducts" PRIMARY KEY ("Id");


--
-- Name: Suppliers PK_Suppliers; Type: CONSTRAINT; Schema: sup; Owner: postgres
--

ALTER TABLE ONLY sup."Suppliers"
    ADD CONSTRAINT "PK_Suppliers" PRIMARY KEY ("Id");


--
-- Name: IX_SupplierProducts_ProductId; Type: INDEX; Schema: sup; Owner: postgres
--

CREATE UNIQUE INDEX "IX_SupplierProducts_ProductId" ON sup."SupplierProducts" USING btree ("ProductId") WHERE ("IsPreferred" AND "IsActive");


--
-- Name: IX_SupplierProducts_SupplierId_ProductId; Type: INDEX; Schema: sup; Owner: postgres
--

CREATE UNIQUE INDEX "IX_SupplierProducts_SupplierId_ProductId" ON sup."SupplierProducts" USING btree ("SupplierId", "ProductId") WHERE "IsActive";


--
-- Name: SupplierProducts FK_SupplierProducts_Suppliers_SupplierId; Type: FK CONSTRAINT; Schema: sup; Owner: postgres
--

ALTER TABLE ONLY sup."SupplierProducts"
    ADD CONSTRAINT "FK_SupplierProducts_Suppliers_SupplierId" FOREIGN KEY ("SupplierId") REFERENCES sup."Suppliers"("Id") ON DELETE RESTRICT;


--
-- PostgreSQL database dump complete
--

\unrestrict dBN8IbQ9ldLEeqP4KScnaaE6Vgu7AoRs0bZIz6YFFYCPXhXPXz1PKwvCycSQX0O

